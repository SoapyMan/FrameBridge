cmake_minimum_required(VERSION 3.24)
project(fk-remote-agent VERSION 0.4.0 LANGUAGES C CXX)

# A standalone project, independent of Full Keyboard's build: it needs only
# libxcb (with XFixes and XRes) and the kernel's uinput header.
set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_C_STANDARD 11)
if(NOT CMAKE_BUILD_TYPE)
    set(CMAKE_BUILD_TYPE RelWithDebInfo)
endif()

find_package(PkgConfig REQUIRED)
pkg_check_modules(XCB REQUIRED IMPORTED_TARGET xcb xcb-xfixes xcb-res)

add_library(fkremote_protocol STATIC ../protocol/fkremote_protocol.c)
target_include_directories(fkremote_protocol PUBLIC ../protocol)

add_executable(fk-remote-agent
    src/main.cpp
    src/session.cpp
    src/uinput_mouse.cpp
    src/uinput_sink.cpp
    src/vr_keyboard.cpp
    src/xkb_layout.cpp
    src/x11_clipboard.cpp)
# Only openvr.h: libopenvr_api.so is opened at run time (vr_keyboard.cpp).
target_include_directories(fk-remote-agent PRIVATE ../../third_party/openvr)
target_compile_options(fk-remote-agent PRIVATE -Wall -Wextra)
target_link_libraries(fk-remote-agent PRIVATE fkremote_protocol PkgConfig::XCB ${CMAKE_DL_LIBS})

add_executable(fkremote-protocol-tests tests/protocol_tests.c)
target_link_libraries(fkremote-protocol-tests PRIVATE fkremote_protocol)
enable_testing()
add_test(NAME protocol COMMAND fkremote-protocol-tests)

install(TARGETS fk-remote-agent RUNTIME DESTINATION bin)
