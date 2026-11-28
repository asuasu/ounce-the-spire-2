BUILD_IMAGE ?= ounce-devkit:latest
ENGINE_IMAGE ?= ounce-godot-build:latest
DEVKIT_DIR ?= $(CURDIR)/work/ounce-devkit
GAME_PCK ?= $(CURDIR)/game/SlayTheSpire2.app/Contents/Resources/Slay the Spire 2.pck
MANAGED_DIR ?= $(CURDIR)/game/SlayTheSpire2.app/Contents/Resources/data_sts2_macos_arm64
PROFILE ?= v0.111.1
TARGET ?= template_release
JOBS ?=
DOTNET ?= $(CURDIR)/work/dotnet-sdk/dotnet

.PHONY: setup image managed verify mono coreclr spine engine package release clean

setup:
	sh tools/setup.sh

image:
	docker build -t $(BUILD_IMAGE) $(DEVKIT_DIR)
	docker build -f docker/Dockerfile -t $(ENGINE_IMAGE) .

managed:
	$(DOTNET) build runtime/switch2-managed/Switch2Compat.csproj --configuration Release --nologo

verify:
	python3 tools/verify_game.py --manifest manifests/$(PROFILE).json --pck "$(GAME_PCK)" --managed-dir "$(MANAGED_DIR)"

mono:
	docker run --rm -v "$(CURDIR):/work" -w /work $(BUILD_IMAGE) sh /work/runtime/build-mono-switch2.sh

coreclr:
	docker run --rm -v "$(CURDIR):/work" -w /work $(BUILD_IMAGE) sh /work/runtime/build-coreclr-switch2.sh

spine:
	docker run --rm -v "$(CURDIR):/work" -w /work -e JOBS="$(JOBS)" $(ENGINE_IMAGE) sh /work/engine/build-spine2.sh

engine: coreclr spine
	docker run --rm -v "$(CURDIR):/work" -w /work -e JOBS="$(JOBS)" -e STS2_PROFILE="$(PROFILE)" $(ENGINE_IMAGE) sh /work/engine/build-switch2.sh

package: engine managed verify
	python3 tools/package_sts2.py --pck "$(GAME_PCK)" --managed-dir "$(MANAGED_DIR)" --output dist/switch/sts2

release: engine managed verify
	python3 tools/package_sts2.py --release --output dist/release/sts2-switch2

clean:
	rm -rf build dist
