# Third-party code

## OpenVR header

`openvr/openvr.h` is Valve's OpenVR 2.15.6 header, taken from
https://github.com/sasaken1102r/frame-perf-overlay at commit
`61c597c4f57624339c222094582f15da32016716` (as vendored by Full Keyboard for
Steam Frame). `openvr/LICENSE` is the BSD license from Valve's OpenVR
repository. The agent only compiles against the header; `libopenvr_api.so` is
loaded at run time from the installed SteamVR and is not redistributed.
