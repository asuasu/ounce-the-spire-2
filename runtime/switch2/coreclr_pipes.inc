#define CORECLR_PIPE_COUNT 32
#define CORECLR_PIPE_FD_BASE 0x10000
#define CORECLR_PIPE_CAPACITY 4096

typedef struct {
    bool used;
    bool read_closed;
    bool write_closed;
    bool nonblocking;
    Mutex lock;
    CondVar readable;
    CondVar writable;
    size_t read_position;
    size_t write_position;
    size_t available;
    uint8_t data[CORECLR_PIPE_CAPACITY];
} CoreClrPipe;

static CoreClrPipe coreclr_pipes[CORECLR_PIPE_COUNT];
static Mutex coreclr_pipe_table_lock;

static CoreClrPipe *coreclr_pipe_for_fd(int fd)
{
    unsigned int index = (unsigned int)(fd - CORECLR_PIPE_FD_BASE) / 2;
    if (index >= CORECLR_PIPE_COUNT)
        return NULL;
    CoreClrPipe *pipe = &coreclr_pipes[index];
    return pipe->used ? pipe : NULL;
}

int pipe(int descriptors[2])
{
    mutexLock(&coreclr_pipe_table_lock);
    for (unsigned int i = 0; i < CORECLR_PIPE_COUNT; i++) {
        CoreClrPipe *pipe = &coreclr_pipes[i];
        if (pipe->used)
            continue;
        memset(pipe, 0, sizeof(*pipe));
        mutexInit(&pipe->lock);
        condvarInit(&pipe->readable);
        condvarInit(&pipe->writable);
        pipe->used = true;
        descriptors[0] = CORECLR_PIPE_FD_BASE + (int)i * 2;
        descriptors[1] = descriptors[0] + 1;
        mutexUnlock(&coreclr_pipe_table_lock);
        return 0;
    }
    mutexUnlock(&coreclr_pipe_table_lock);
    errno = EMFILE;
    return -1;
}

int pipe2(int descriptors[2], int flags)
{
    int result = pipe(descriptors);
    if (result == 0 && (flags & O_NONBLOCK)) {
        CoreClrPipe *pipe = coreclr_pipe_for_fd(descriptors[0]);
        pipe->nonblocking = true;
    }
    return result;
}

ssize_t switch2_read(int fd, void *buffer, size_t count)
{
    CoreClrPipe *pipe = coreclr_pipe_for_fd(fd);
    if (!pipe || (fd & 1))
        return read(fd, buffer, count);

    mutexLock(&pipe->lock);
    if (pipe->available == 0 && !pipe->write_closed && pipe->nonblocking) {
        mutexUnlock(&pipe->lock);
        errno = EAGAIN;
        return -1;
    }
    while (pipe->available == 0 && !pipe->write_closed)
        condvarWait(&pipe->readable, &pipe->lock);
    if (pipe->available == 0) {
        mutexUnlock(&pipe->lock);
        return 0;
    }
    if (count > pipe->available)
        count = pipe->available;
    size_t first = CORECLR_PIPE_CAPACITY - pipe->read_position;
    if (first > count)
        first = count;
    memcpy(buffer, pipe->data + pipe->read_position, first);
    if (count > first)
        memcpy((uint8_t *)buffer + first, pipe->data, count - first);
    pipe->read_position = (pipe->read_position + count) % CORECLR_PIPE_CAPACITY;
    pipe->available -= count;
    condvarWake(&pipe->writable, -1);
    mutexUnlock(&pipe->lock);
    return (ssize_t)count;
}

ssize_t switch2_write(int fd, const void *buffer, size_t count)
{
    CoreClrPipe *pipe = coreclr_pipe_for_fd(fd);
    if (!pipe || !(fd & 1))
        return write(fd, buffer, count);
    if (count == 0)
        return 0;

    mutexLock(&pipe->lock);
    if (pipe->read_closed) {
        mutexUnlock(&pipe->lock);
        errno = EPIPE;
        return -1;
    }
    while (pipe->available == CORECLR_PIPE_CAPACITY && !pipe->read_closed) {
        if (pipe->nonblocking) {
            mutexUnlock(&pipe->lock);
            errno = EAGAIN;
            return -1;
        }
        condvarWait(&pipe->writable, &pipe->lock);
    }
    if (pipe->read_closed) {
        mutexUnlock(&pipe->lock);
        errno = EPIPE;
        return -1;
    }
    size_t space = CORECLR_PIPE_CAPACITY - pipe->available;
    if (count > space)
        count = space;
    size_t first = CORECLR_PIPE_CAPACITY - pipe->write_position;
    if (first > count)
        first = count;
    memcpy(pipe->data + pipe->write_position, buffer, first);
    if (count > first)
        memcpy(pipe->data, (const uint8_t *)buffer + first, count - first);
    pipe->write_position = (pipe->write_position + count) % CORECLR_PIPE_CAPACITY;
    pipe->available += count;
    condvarWake(&pipe->readable, -1);
    mutexUnlock(&pipe->lock);
    return (ssize_t)count;
}

int switch2_close(int fd)
{
    CoreClrPipe *pipe = coreclr_pipe_for_fd(fd);
    if (!pipe)
        return close(fd);

    mutexLock(&pipe->lock);
    if (fd & 1)
        pipe->write_closed = true;
    else
        pipe->read_closed = true;
    const bool both_closed = pipe->read_closed && pipe->write_closed;
    condvarWake(&pipe->readable, -1);
    condvarWake(&pipe->writable, -1);
    mutexUnlock(&pipe->lock);
    // Give the slot back once both ends are closed; otherwise pipe() fails for good after
    // 32 pipes over the life of the process.
    if (both_closed) {
        mutexLock(&coreclr_pipe_table_lock);
        pipe->used = false;
        mutexUnlock(&coreclr_pipe_table_lock);
    }
    return 0;
}

int switch2_poll(struct pollfd *fds, nfds_t count, int timeout)
{
    bool has_pipe = false;
    for (nfds_t i = 0; i < count; i++)
        has_pipe |= coreclr_pipe_for_fd(fds[i].fd) != NULL;
    if (!has_pipe)
        return poll(fds, count, timeout);

    uint64_t deadline = 0;
    if (timeout > 0)
        deadline = armGetSystemTick() + (uint64_t)timeout * armGetSystemTickFreq() / 1000;
    for (;;) {
        int ready = 0;
        for (nfds_t i = 0; i < count; i++) {
            CoreClrPipe *pipe = coreclr_pipe_for_fd(fds[i].fd);
            fds[i].revents = 0;
            if (!pipe)
                continue;
            mutexLock(&pipe->lock);
            if ((fds[i].events & POLLIN) && pipe->available)
                fds[i].revents |= POLLIN;
            if (pipe->write_closed)
                fds[i].revents |= POLLHUP;
            mutexUnlock(&pipe->lock);
            if (fds[i].revents)
                ready++;
        }
        if (ready || timeout == 0 || (timeout > 0 && armGetSystemTick() >= deadline))
            return ready;
        svcSleepThread(1000000);
    }
}
