# Third-party code

## OpenVR headers

`openvr/openvr.h` is Valve's OpenVR 2.15.6 header, taken from
https://github.com/sasaken1102r/frame-perf-overlay at commit
`61c597c4f57624339c222094582f15da32016716`. `openvr/LICENSE` is the BSD license from Valve's OpenVR
repository. The agent only compiles against the header; `libopenvr_api.so` is
loaded at run time from the installed SteamVR and is not redistributed.

`openvr/openvr_driver.h` is from OpenVR 2.2.3, https://github.com/ValveSoftware/openvr at commit
`f51d87ecf8f7903e859b0aa4d617ff1e5f33db5a`, unchanged. It asks SteamVR for the same driver interface
versions as the header SteamVR ships on the Frame. The SteamVR driver compiles against it.

## AppImage runtime

The Frame package (`packaging/frame/package.sh`) starts with AppImage's
type2-runtime for aarch64: `runtime-aarch64` of release `20251108` from
https://github.com/AppImage/type2-runtime (commit
`dd6cebedcbddde9c82f89b011e8e1d40b6e43868`), SHA-256
`00cbdfcf917cc6c0ff6d3347d59e0ca1f7f45a6df1a428a0d6d8a78664d87444`. The build
downloads it and checks that hash; the binary is not kept in this
repository. `appimage-runtime/LICENSE` is its MIT license, shipped inside the
AppImage too.

## Wayland protocol

`wayland-protocols/ext-data-control-v1.xml` is from wayland-protocols 1.47
(https://gitlab.freedesktop.org/wayland/wayland-protocols, `staging/ext-data-control`), as SteamOS ships
it, unchanged. The agent's build makes C code of it with `wayland-scanner`.
`wayland-protocols/LICENSE` is its license, shipped inside the AppImage too.

## Roboto

`roboto/Roboto-Regular.ttf` and `roboto/Roboto-Medium.ttf` are Google's Roboto, from `src/hinted` of
https://github.com/googlefonts/roboto-2 at commit `38062f4b4a0be4346d07a928408da21602545e9e`, made smaller with
`tools/trim_font.py`: only the outlines of Latin, Greek and Cyrillic letters and the tables that drawing needs
are left. The banners in the headset are drawn with them. SHA-256 of the originals:
`56a45233d29f11b4dfb86d248e921939d115778f87325e7ae8cc108383d6664d` (Regular),
`2879a5ecb7fbfa13a7fc3e2cdd7fecbf73aa45e91b541dfdfa2c442eed0aac21` (Medium). `roboto/LICENSE` is their license,
Apache 2.0.

## StbTrueTypeSharp

The PC program takes StbTrueTypeSharp 1.26.13 (https://github.com/StbSharp/StbTrueTypeSharp), a C# port of
stb_truetype, from NuGet; it isn't kept here. It is in the public domain (Unlicense) or, as one chooses, under
the MIT license.
