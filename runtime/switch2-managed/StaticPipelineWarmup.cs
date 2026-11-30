using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.TopBar;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using GodotFileAccess = Godot.FileAccess;

namespace Switch2Compat;

internal static class StaticPipelineWarmup
{
    // 2: each canvas material is also drawn as a nine-patch, a polygon and a line.
    private const int FormatVersion = 2;
    private const string ManifestPath = "user://static_pipeline_warmup_v1.manifest";
    private const string PackPath = "/switch/sts2/Slay the Spire 2.pck";
    private static readonly HashSet<ulong> SeenMaterials = new();
    private static Assembly? gameAssembly;
    private static MethodInfo? unhandledInput;
    private static MethodInfo? deckNotification;
    private static MethodInfo? mapNotification;
    private static SceneTree? tree;
    private static CanvasLayer? overlay;
    private static CanvasLayer? loadingOverlay;
    private static Label? loadingStatusLabel;
    private static Label? statusLabel;
    private static Control? previousFocus;
    private static SubViewport? viewport;
    private static Node? warmRoot;
    private static string expectedManifest = "";
    private static string currentPath = "";
    private static bool traceCurrentResource;
    private static int renderedBatches;

    internal static void Initialize(Assembly assembly)
    {
        gameAssembly = assembly;
        Type preload = assembly.GetType("MegaCrit.Sts2.Core.Assets.PreloadManager", throwOnError: true)!;
        MethodInfo source = preload.GetMethod("LoadCommonAndMainMenuAssets", BindingFlags.Public | BindingFlags.Static)!;
        MethodInfo target = typeof(StaticPipelineWarmup).GetMethod(nameof(LoadCommonAndWarmup),
            BindingFlags.NonPublic | BindingFlags.Static)!;
        Bootstrap.Redirect(source, target);
        Console.WriteLine("STS2 WARMUP: static pipeline warm-up initialized");
    }

    private static async Task LoadCommonAndWarmup()
    {
        // The first point after bootstrap where Godot APIs are usable.
        PipelineStallLog.Initialize();
        try
        {
            Type preload = gameAssembly!.GetType("MegaCrit.Sts2.Core.Assets.PreloadManager")!;
            object cache = preload.GetProperty("Cache", BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;
            cache.GetType().GetMethod("UnloadMissedCacheAssets")!.Invoke(cache, null);

            Type assetSets = gameAssembly!.GetType("MegaCrit.Sts2.Core.Assets.AssetSets")!;
            object common = GetStaticValue(assetSets, "CommonAssets");
            object mainMenu = GetStaticValue(assetSets, "MainMenuSet");
            var sets = new IEnumerable<string>[] { (IEnumerable<string>)common, (IEnumerable<string>)mainMenu };
            MethodInfo loadSets = preload.GetMethod("LoadAssetSets", BindingFlags.NonPublic | BindingFlags.Static)!;
            Task sessionTask = (Task)loadSets.Invoke(null, new object[] { "Common", sets })!;
            await sessionTask;
            object session = sessionTask.GetType().GetProperty("Result")!.GetValue(sessionTask)!;
            _ = ShowLoadingProgress(session);
            _ = WaitForCompletionAndWarmup(session);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"STS2 WARMUP: original Common load failed: {ex}");
            throw;
        }
    }

    private static bool ContainsLoadingText(Node node)
    {
        if (node is Label label && label.Text.Contains("Loading game assets", StringComparison.Ordinal))
            return true;
        foreach (Node child in node.GetChildren())
        {
            if (ContainsLoadingText(child))
                return true;
        }
        return false;
    }

    private static async Task ShowLoadingProgress(object session)
    {
        try
        {
            SceneTree progressTree = (SceneTree)Engine.GetMainLoop();
            foreach (Node child in progressTree.Root.GetChildren())
            {
                if (child is Panel existing && existing.Visible && ContainsLoadingText(existing))
                    existing.Visible = false;
            }
            loadingOverlay = new CanvasLayer { Layer = 1999 };
            progressTree.Root.AddChild(loadingOverlay);
            var panel = new Panel { Position = new Vector2(560, 420), Size = new Vector2(800, 240) };
            loadingOverlay.AddChild(panel);
            loadingStatusLabel = new Label
            {
                Position = new Vector2(20, 20),
                Size = new Vector2(760, 200),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Text = "Loading game assets...",
            };
            panel.AddChild(loadingStatusLabel);
            Type type = session.GetType();
            FieldInfo loadedField = type.GetField("_totalLoaded", BindingFlags.NonPublic | BindingFlags.Instance)!;
            FieldInfo queueField = type.GetField("_toLoad", BindingFlags.NonPublic | BindingFlags.Instance)!;
            FieldInfo activeField = type.GetField("_loading", BindingFlags.NonPublic | BindingFlags.Instance)!;
            FieldInfo finalizingField = type.GetField("_finalizing", BindingFlags.NonPublic | BindingFlags.Instance)!;
            FieldInfo vfxField = type.GetField("_vfxScenes", BindingFlags.NonPublic | BindingFlags.Instance)!;
            FieldInfo currentVfxField = type.GetField("_currentVfxPath", BindingFlags.NonPublic | BindingFlags.Instance)!;
            PropertyInfo completedProperty = type.GetProperty("IsCompleted")!;
            int total = (int)queueField.GetValue(session)!.GetType().GetProperty("Count")!.GetValue(queueField.GetValue(session)!)! +
                (int)vfxField.GetValue(session)!.GetType().GetProperty("Count")!.GetValue(vfxField.GetValue(session)!)!;
            while (!(bool)completedProperty.GetValue(session)!)
            {
                int loaded = (int)loadedField.GetValue(session)!;
                int active = (int)activeField.GetValue(session)!.GetType().GetProperty("Count")!.GetValue(activeField.GetValue(session)!)! +
                    (int)finalizingField.GetValue(session)!.GetType().GetProperty("Count")!.GetValue(finalizingField.GetValue(session)!)!;
                int vfx = (int)vfxField.GetValue(session)!.GetType().GetProperty("Count")!.GetValue(vfxField.GetValue(session)!)!;
                string current = (string?)currentVfxField.GetValue(session) ?? "";
                loadingStatusLabel.Text = $"Loading game assets...\n{loaded}/{total} resources\nactive={active} vfx={vfx}\n{current}";
                await progressTree.ToSignal(progressTree, SceneTree.SignalName.ProcessFrame);
            }
            loadingOverlay.GetParent()?.RemoveChild(loadingOverlay);
            loadingOverlay.Free();
            loadingOverlay = null;
            loadingStatusLabel = null;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"STS2 WARMUP: loading progress failed: {ex}");
            if (loadingOverlay != null)
            {
                loadingOverlay.GetParent()?.RemoveChild(loadingOverlay);
                loadingOverlay.Free();
                loadingOverlay = null;
            }
            loadingStatusLabel = null;
        }
    }

    private static async Task WaitForCompletionAndWarmup(object session)
    {
        MethodInfo wait = session.GetType().GetMethod("WaitForCompletion", BindingFlags.Public | BindingFlags.Instance)!;
        await (Task)wait.Invoke(session, null)!;
        await Run();
    }

    private static object GetStaticValue(Type type, string name)
    {
        FieldInfo? field = type.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        if (field != null)
            return field.GetValue(null)!;
        return type.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
    }

    private static async Task Run()
    {
        try
        {
            expectedManifest = BuildManifest();
            if (!NeedsWarmup())
            {
                Console.WriteLine("STS2 WARMUP: manifest matches; skipping");
                return;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"STS2 WARMUP: metadata failed; skipping: {ex}");
            return;
        }

        tree = (SceneTree)Engine.GetMainLoop();
        PipelineStallLog.Suspend(true, "static pipeline warm-up");
        SuppressControllerInput();
        SuppressDeckNotification();
        SuppressMapNotification();
        CreateOverlay();
        // The engine saves the PSO cache only at safe points, not while pipelines are created.
        // The end of the scan is one: ask for a save of the complete cache then.
        try
        {
            CreateViewport();
            long baselineObjects = (long)Performance.GetMonitor(Performance.Monitor.ObjectCount);
            long baselineResources = (long)Performance.GetMonitor(Performance.Monitor.ObjectResourceCount);
            long baselineNodes = (long)Performance.GetMonitor(Performance.Monitor.ObjectNodeCount);
            long baselineManaged = GC.GetTotalMemory(true);
            Console.WriteLine($"STS2 WARMUP: baseline objects={baselineObjects} resources={baselineResources} nodes={baselineNodes} managed={baselineManaged}");
            Console.WriteLine("STS2 WARMUP: static resource scan begin");
            List<string> paths = EnumerateResources().OrderBy(path => path, StringComparer.Ordinal).ToList();
            Console.WriteLine($"STS2 WARMUP: candidate resources={paths.Count}");
            int completed = 0;
            foreach (string path in paths)
            {
                currentPath = path;
                traceCurrentResource = path.StartsWith("res://scenes/debug/", StringComparison.Ordinal) ||
                    path.Equals("res://scenes/game.tscn", StringComparison.Ordinal);
                Console.WriteLine($"STS2 WARMUP: begin path={path}");
                await WarmResource(path);
                completed++;
                if (completed % 16 == 0)
                {
                    ReleaseManagedReferences();
                    int batches = renderedBatches;
                    long objects = (long)Performance.GetMonitor(Performance.Monitor.ObjectCount);
                    long resources = (long)Performance.GetMonitor(Performance.Monitor.ObjectResourceCount);
                    long nodes = (long)Performance.GetMonitor(Performance.Monitor.ObjectNodeCount);
                    Console.WriteLine($"STS2 WARMUP: progress={completed}/{paths.Count} batches={batches} objects={objects} resources={resources} nodes={nodes} managed={GC.GetTotalMemory(false)}");
                }
                await RenderFrame();
                UpdateLabel($"Warming up graphics pipelines...\n{completed}/{paths.Count} resources\n{path}");
            }
            await RenderPending();
            UpdateLabel("Validating memory cleanup...");
            ReleaseViewport();
            for (int i = 0; i < 4; i++)
            {
                ReleaseManagedReferences();
                for (int frame = 0; frame < 30; frame++)
                    await RenderFrame();
            }
            long finalObjects = (long)Performance.GetMonitor(Performance.Monitor.ObjectCount);
            long finalResources = (long)Performance.GetMonitor(Performance.Monitor.ObjectResourceCount);
            long finalNodes = (long)Performance.GetMonitor(Performance.Monitor.ObjectNodeCount);
            long finalManaged = GC.GetTotalMemory(false);
            Console.WriteLine($"STS2 WARMUP: heap objects={baselineObjects}->{finalObjects} resources={baselineResources}->{finalResources} nodes={baselineNodes}->{finalNodes} managed={baselineManaged}->{finalManaged}");
            if (finalObjects > baselineObjects + 2048 || finalResources > baselineResources + 1024 ||
                finalNodes > baselineNodes + 64 || finalManaged > baselineManaged + 256 * 1024 * 1024)
            {
                Console.Error.WriteLine("STS2 WARMUP: heap validation failed; manifest not written");
            }
            else
            {
                WriteManifest();
                Console.WriteLine($"STS2 WARMUP: complete resources={paths.Count} batches={renderedBatches}");
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"STS2 WARMUP: failed open: {ex}");
        }
        finally
        {
            Bootstrap.RequestPipelineCacheSave();
            int drawn = renderedBatches;
            Cleanup();
            PipelineStallLog.Suspend(false, $"warm-up drew {drawn} materials");
        }
    }

    private static bool NeedsWarmup()
    {
        if (!GodotFileAccess.FileExists(ManifestPath) || !HasPipelineCache())
            return true;
        string current = GodotFileAccess.GetFileAsString(ManifestPath).Replace("\r\n", "\n").Trim();
        return current != expectedManifest.Trim();
    }

    private static bool HasPipelineCache()
    {
        using DirAccess? directory = DirAccess.Open("user://vulkan");
        if (directory == null)
            return false;
        foreach (string file in directory.GetFiles())
        {
            if (file.EndsWith(".cache", StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static string BuildManifest()
    {
        string game = Fingerprint(NormalizePath(gameAssembly!.Location), false);
        string godot = Fingerprint(NormalizePath(typeof(GodotObject).Assembly.Location), false);
        string pack = Fingerprint(PackPath, true);
        var text = new StringBuilder();
        text.AppendLine($"format={FormatVersion}");
        text.AppendLine($"game={game}");
        text.AppendLine($"godot={godot}");
        text.AppendLine($"pack={pack}");
        text.AppendLine($"renderer={RenderingServer.GetCurrentRenderingMethod()}");
        text.AppendLine($"adapter={RenderingServer.GetVideoAdapterName()}");
        text.AppendLine("driver=validated-by-pso-header");
        return text.ToString();
    }

    private static string NormalizePath(string path)
    {
        return path.StartsWith("sdmc:", StringComparison.Ordinal) ? path.Substring(5) : path;
    }

    private static string Fingerprint(string path, bool tailOnly)
    {
        using FileStream stream = System.IO.File.OpenRead(path);
        long length = stream.Length;
        if (tailOnly && length > 16 * 1024 * 1024)
            stream.Seek(length - 8 * 1024 * 1024, SeekOrigin.Begin);
        byte[] buffer = new byte[65536];
        ulong hash = 14695981039346656037UL;
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            for (int i = 0; i < read; i++)
                hash = unchecked((hash ^ buffer[i]) * 1099511628211UL);
        }
        return $"{length:X16}:{hash:X16}";
    }

    private static void WriteManifest()
    {
        using GodotFileAccess? file = GodotFileAccess.Open(ManifestPath, GodotFileAccess.ModeFlags.Write);
        if (file == null)
            throw new InvalidOperationException("Could not write warm-up manifest");
        file.StoreString(expectedManifest);
        file.Flush();
    }

    private static IEnumerable<string> EnumerateResources()
    {
        var pending = new Stack<string>();
        pending.Push("res://");
        while (pending.Count > 0)
        {
            string path = pending.Pop();
            using DirAccess? directory = DirAccess.Open(path);
            if (directory == null)
                continue;
            foreach (string file in directory.GetFiles())
            {
                string resource = path.PathJoin(file);
                if (resource.EndsWith(".tres", StringComparison.Ordinal) ||
                    resource.EndsWith(".tscn", StringComparison.Ordinal) ||
                    resource.EndsWith(".gdshader", StringComparison.Ordinal))
                    yield return resource;
            }
            foreach (string child in directory.GetDirectories())
            {
                if (child != ".godot" && child != "addons")
                    pending.Push(path.PathJoin(child));
            }
        }
    }

    private static async Task WarmResource(string path)
    {
        try
        {
            if (path.EndsWith(".gdshader", StringComparison.Ordinal))
            {
                using Shader? shader = ResourceLoader.Load<Shader>(path);
                if (shader != null)
                {
                    using var material = new ShaderMaterial { Shader = shader };
                    await QueueMaterial(material, null);
                }
                return;
            }
            if (path.EndsWith(".tres", StringComparison.Ordinal))
            {
                using Resource? resource = ResourceLoader.Load<Resource>(path);
                if (resource is Material material)
                    await QueueMaterial(material, null);
                return;
            }
            using PackedScene? scene = ResourceLoader.Load<PackedScene>(path);
            if (traceCurrentResource)
                Console.WriteLine($"STS2 WARMUP: trace scene loaded path={currentPath}");
            if (scene == null)
                return;
            Node? instance = scene.Instantiate();
            if (traceCurrentResource)
                Console.WriteLine($"STS2 WARMUP: trace scene instantiated path={currentPath}");
            if (instance == null)
                return;
            await CollectMaterials(instance);
            if (traceCurrentResource)
                Console.WriteLine($"STS2 WARMUP: trace materials collected path={currentPath} batches={renderedBatches}");
            FreeScene(instance, "");
            if (traceCurrentResource)
                Console.WriteLine($"STS2 WARMUP: trace scene freed path={currentPath}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"STS2 WARMUP: skip path={path}: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static void FreeScene(Node node, string path)
    {
        string nodePath = path + "/" + node.Name;
        foreach (Node child in GetWarmupChildren(node))
            FreeScene(child, nodePath);
        if (traceCurrentResource)
            Console.WriteLine($"STS2 WARMUP: trace freeing node={nodePath} type={node.GetType().Name}");
        node.Free();
    }

    private static async Task CollectMaterials(Node node)
    {
        if (node is CanvasItem canvas)
        {
            using Material? material = canvas.Material;
            if (material != null)
                await QueueMaterial(material, node);
        }
        if (node is GeometryInstance3D geometry)
        {
            using Material? material = geometry.MaterialOverride;
            if (material != null)
                await QueueMaterial(material, node);
        }
        if (node is GpuParticles2D particles2D)
        {
            using Material? material = particles2D.ProcessMaterial;
            if (material != null)
                await QueueMaterial(material, node);
        }
        if (node is GpuParticles3D particles3D)
        {
            using Material? material = particles3D.ProcessMaterial;
            if (material != null)
                await QueueMaterial(material, node);
        }
        foreach (Node child in GetWarmupChildren(node))
            await CollectMaterials(child);
    }

    private static IEnumerable<Node> GetWarmupChildren(Node node)
    {
        if (currentPath.Equals("res://scenes/game.tscn", StringComparison.Ordinal) &&
            node.Name.Equals("Game") && node.GetParent() == null)
        {
            string[] children = {
                "ScreenShake", "HitStop", "FeedbackOpener", "InputManager", "HotkeyManager", "CursorManager",
                "RootSceneContainer", "InspectionContainer", "RemoteCursorContainer", "ReactionWheel",
                "ReactionContainer", "HoverTipsContainer", "ModalContainer", "GameTransitionRect",
                "MultiplayerTimeoutOverlay", "WorldEnvironment", "MuteInBackgroundHandler",
                "BackgroundModeHandler", "AssetLoader",
            };
            foreach (string child in children)
                yield return node.GetNode<Node>(child);
            yield break;
        }
        foreach (Node child in node.GetChildren())
            yield return child;
    }

    private static async Task QueueMaterial(Material material, Node? source)
    {
        ulong id = material.GetInstanceId();
        if (!SeenMaterials.Add(id))
            return;
        CreateTestObject(material);
        renderedBatches++;
        if (traceCurrentResource && renderedBatches % 8 == 0)
            Console.WriteLine($"STS2 WARMUP: trace batch={renderedBatches} node={source?.Name} type={material.GetType().Name} material={material.ResourcePath}");
        if (warmRoot!.GetChildCount() >= 32)
            await RenderPending();
    }

    private static void CreateTestObject(Material material)
    {
        string shaderCode = (material as ShaderMaterial)?.Shader?.Code ?? "";
        if (material is ParticleProcessMaterial || shaderCode.Contains("shader_type particles", StringComparison.Ordinal))
        {
            var particles = new GpuParticles2D
            {
                Amount = 1,
                Lifetime = 0.2,
                Emitting = true,
                ProcessMaterial = material,
                Position = new Vector2(320, 240),
            };
            warmRoot!.AddChild(particles);
        }
        else if (material is CanvasItemMaterial || shaderCode.Contains("shader_type canvas_item", StringComparison.Ordinal) || shaderCode.Length == 0)
        {
            CreateCanvasTestObjects(material);
        }
        else
        {
            var mesh = new MeshInstance3D
            {
                Mesh = new QuadMesh { Size = new Vector2(1, 1) },
                MaterialOverride = material,
            };
            warmRoot!.AddChild(mesh);
        }
    }

    // The 2D renderer builds a separate shader for each kind of draw command, and the driver
    // caches each one separately. Draw every canvas material once per common kind: a rect (quad
    // variant), a nine-patch, a polygon (attributes variant: Polygon2D, Line2D, meshes, Spine,
    // particles) and a line (primitive variant). The driver's shader key ignores the target
    // format, blend and vertex layout, so one draw per kind is enough.
    private static void CreateCanvasTestObjects(Material material)
    {
        // Up to eight materials per batch (32 nodes), side by side.
        float x = 8 + (warmRoot!.GetChildCount() / 3 % 8) * 76;
        const float y = 8;
        warmRoot.AddChild(new ColorRect
        {
            Material = material,
            Position = new Vector2(x, y),
            Size = new Vector2(32, 32),
            Color = Colors.White,
        });
        warmRoot.AddChild(new NinePatchRect
        {
            Material = material,
            Texture = WhiteTexture(),
            Position = new Vector2(x + 36, y),
            Size = new Vector2(32, 32),
            PatchMarginLeft = 1,
            PatchMarginTop = 1,
            PatchMarginRight = 1,
            PatchMarginBottom = 1,
        });
        warmRoot.AddChild(new Polygon2D
        {
            Material = material,
            Position = new Vector2(x, y + 36),
            Polygon = new[] { new Vector2(0, 0), new Vector2(32, 0), new Vector2(0, 32) },
            Color = Colors.White,
        });
        // A one-pixel line (negative width) is a primitive command, not a polygon. A node would
        // clear it on its first redraw, so it goes on a canvas item of its own.
        Rid line = RenderingServer.CanvasItemCreate();
        RenderingServer.CanvasItemSetParent(line, viewport!.FindWorld2D().Canvas);
        RenderingServer.CanvasItemSetMaterial(line, material.GetRid());
        RenderingServer.CanvasItemAddLine(line, new Vector2(x + 36, y + 36), new Vector2(x + 68, y + 68), Colors.White, -1.0f);
        lineItems.Add(line);
    }

    private static readonly List<Rid> lineItems = new();

    private static void FreeLineItems()
    {
        foreach (Rid line in lineItems)
            RenderingServer.FreeRid(line);
        lineItems.Clear();
    }

    private static ImageTexture? whiteTexture;

    private static ImageTexture WhiteTexture()
    {
        if (whiteTexture == null)
        {
            Image image = Image.CreateEmpty(4, 4, false, Image.Format.Rgba8);
            image.Fill(Colors.White);
            whiteTexture = ImageTexture.CreateFromImage(image);
        }
        return whiteTexture;
    }

    private static async Task RenderPending()
    {
        if (warmRoot!.GetChildCount() == 0 && lineItems.Count == 0)
            return;
        await RenderFrame();
        await RenderFrame();
        foreach (Node child in warmRoot.GetChildren())
            child.Free();
        FreeLineItems();
    }

    private static void ReleaseManagedReferences()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    private static async Task RenderFrame()
    {
        await tree!.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
    }

    private static void CreateViewport()
    {
        viewport = new SubViewport
        {
            Size = new Vector2I(640, 480),
            OwnWorld3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
        };
        tree!.Root.AddChild(viewport);
        warmRoot = new Node();
        viewport.AddChild(warmRoot);
        var camera = new Camera3D { Position = new Vector3(0, 0, 3), Current = true };
        viewport.AddChild(camera);
        var light = new DirectionalLight3D { RotationDegrees = new Vector3(-35, -25, 0) };
        viewport.AddChild(light);
    }

    private static void SuppressControllerInput()
    {
        Type inputManager = gameAssembly!.GetType("MegaCrit.Sts2.Core.Nodes.CommonUi.NInputManager")!;
        unhandledInput = inputManager.GetMethod("_UnhandledInput", BindingFlags.Public | BindingFlags.Instance)!;
        MethodInfo target = typeof(StaticPipelineWarmup).GetMethod(nameof(SuppressUnhandledInput),
            BindingFlags.NonPublic | BindingFlags.Static)!;
        Bootstrap.Redirect(unhandledInput, target);
    }

    private static void SuppressUnhandledInput(NInputManager manager, InputEvent inputEvent)
    {
    }

    private static void SuppressDeckNotification()
    {
        deckNotification = typeof(NTopBarDeckButton).GetMethod("_Notification", BindingFlags.Public | BindingFlags.Instance)!;
        MethodInfo target = typeof(StaticPipelineWarmup).GetMethod(nameof(SkipDeckNotification),
            BindingFlags.NonPublic | BindingFlags.Static)!;
        Bootstrap.Redirect(deckNotification, target);
    }

    private static void SkipDeckNotification(NTopBarDeckButton button, int what)
    {
    }

    private static void SuppressMapNotification()
    {
        mapNotification = typeof(NMapScreen).GetMethod("_Notification", BindingFlags.Public | BindingFlags.Instance)!;
        MethodInfo target = typeof(StaticPipelineWarmup).GetMethod(nameof(SkipMapNotification),
            BindingFlags.NonPublic | BindingFlags.Static)!;
        Bootstrap.Redirect(mapNotification, target);
    }

    private static void SkipMapNotification(NMapScreen screen, int what)
    {
    }

    private static void CreateOverlay()
    {
        previousFocus = tree!.Root.GuiGetFocusOwner();
        Console.WriteLine($"STS2 WARMUP: previous focus={previousFocus?.Name.ToString() ?? "none"}");
        overlay = new CanvasLayer { Layer = 2000 };
        tree!.Root.AddChild(overlay);
        var blocker = new Control
        {
            Size = new Vector2(1920, 1080),
            MouseFilter = Control.MouseFilterEnum.Stop,
            FocusMode = Control.FocusModeEnum.All,
        };
        overlay.AddChild(blocker);
        blocker.GrabFocus();
        var panel = new Panel { Position = new Vector2(560, 420), Size = new Vector2(800, 240) };
        blocker.AddChild(panel);
        statusLabel = new Label
        {
            Position = new Vector2(20, 20),
            Size = new Vector2(760, 200),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Text = "Warming up graphics pipelines...\nThis runs once for this build.",
        };
        panel.AddChild(statusLabel);
    }

    private static void UpdateLabel(string text)
    {
        if (statusLabel != null)
            statusLabel.Text = text;
    }

    private static void ReleaseViewport()
    {
        FreeLineItems();
        whiteTexture?.Dispose();
        whiteTexture = null;
        if (viewport != null)
        {
            viewport.GetParent()?.RemoveChild(viewport);
            viewport.Free();
            viewport = null;
        }
        warmRoot = null;
    }

    private static void Cleanup()
    {
        if (unhandledInput != null)
        {
            try
            {
                Bootstrap.Restore(unhandledInput);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"STS2 WARMUP: input restore failed: {ex}");
            }
            unhandledInput = null;
        }
        if (deckNotification != null)
        {
            try
            {
                Bootstrap.Restore(deckNotification);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"STS2 WARMUP: deck notification restore failed: {ex}");
            }
            deckNotification = null;
        }
        if (mapNotification != null)
        {
            try
            {
                Bootstrap.Restore(mapNotification);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"STS2 WARMUP: map notification restore failed: {ex}");
            }
            mapNotification = null;
        }
        ReleaseViewport();
        if (overlay != null)
        {
            overlay.GetParent()?.RemoveChild(overlay);
            overlay.Free();
            overlay = null;
        }
        if (tree != null)
        {
            tree.Root.GuiReleaseFocus();
            try
            {
                if (previousFocus != null && GodotObject.IsInstanceValid(previousFocus))
                {
                    previousFocus.GrabFocus();
                }
                else
                {
                    var activeScreen = ActiveScreenContext.Instance.GetCurrentScreen();
                    Control? defaultControl = NGame.Instance?.MainMenu?.DefaultFocusedControl;
                    Console.WriteLine($"STS2 WARMUP: active screen={activeScreen?.GetType().Name ?? "none"} default={defaultControl?.Name.ToString() ?? "none"}");
                    if (defaultControl != null)
                        defaultControl.GrabFocus();
                    else
                        ActiveScreenContext.Instance.FocusOnDefaultControl();
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"STS2 WARMUP: focus restore failed: {ex}");
            }
            Control? restoredFocus = tree.Root.GuiGetFocusOwner();
            Console.WriteLine($"STS2 WARMUP: restored focus={restoredFocus?.Name.ToString() ?? "none"}");
        }
        previousFocus = null;
        warmRoot = null;
        statusLabel = null;
        tree = null;
        currentPath = "";
        traceCurrentResource = false;
        SeenMaterials.Clear();
        renderedBatches = 0;
        Console.WriteLine("STS2 WARMUP: controller input restored");
    }
}
