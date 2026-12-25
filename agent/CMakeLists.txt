cmake_minimum_required(VERSION 3.24)
project(framebridge-agent VERSION 0.7.0 LANGUAGES C CXX)

# The Frame side of FrameBridge: it needs only
# libxcb (with XFixes and XRes) and the kernel's uinput header.
set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_C_STANDARD 11)
if(NOT CMAKE_BUILD_TYPE)
    set(CMAKE_BUILD_TYPE RelWithDebInfo)
endif()

find_package(PkgConfig REQUIRED)
pkg_check_modules(XCB REQUIRED IMPORTED_TARGET xcb xcb-xfixes xcb-res)

add_library(framebridge_protocol STATIC ../protocol/framebridge_protocol.c)
target_include_directories(framebridge_protocol PUBLIC ../protocol)

add_executable(framebridge-agent
    src/battery.cpp
    src/battery_watch.cpp
    src/driver_input.cpp
    src/laser_mouse.cpp
    src/main.cpp
    src/session.cpp
    src/sleep.cpp
    src/uinput_mouse.cpp
    src/uinput_sink.cpp
    src/vr_keyboard.cpp
    src/xkb_layout.cpp
    src/x11_clipboard.cpp)
# Only openvr.h: libopenvr_api.so is opened at run time (vr_keyboard.cpp).
target_include_directories(framebridge-agent PRIVATE ../third_party/openvr)
target_compile_options(framebridge-agent PRIVATE -Wall -Wextra)
target_link_libraries(framebridge-agent PRIVATE framebridge_protocol PkgConfig::XCB ${CMAKE_DL_LIBS})

add_executable(framebridge-protocol-tests tests/protocol_tests.c)
target_link_libraries(framebridge-protocol-tests PRIVATE framebridge_protocol)
enable_testing()
add_test(NAME protocol COMMAND framebridge-protocol-tests)
add_executable(framebridge-battery-tests tests/battery_tests.cpp src/battery.cpp src/battery_watch.cpp
    src/sleep.cpp src/vr_keyboard.cpp)
target_include_directories(framebridge-battery-tests PRIVATE src ../third_party/openvr)
target_link_libraries(framebridge-battery-tests PRIVATE framebridge_protocol ${CMAKE_DL_LIBS})
add_test(NAME battery COMMAND framebridge-battery-tests)

install(TARGETS framebridge-agent RUNTIME DESTINATION bin)
