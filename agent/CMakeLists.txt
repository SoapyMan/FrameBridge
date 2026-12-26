cmake_minimum_required(VERSION 3.24)
project(framebridge-agent VERSION 0.7.0 LANGUAGES C CXX)

# The Frame side of FrameBridge: it needs only
# libxcb (with XFixes and XRes), libwayland-client and the kernel's uinput header.
set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_C_STANDARD 11)
if(NOT CMAKE_BUILD_TYPE)
    set(CMAKE_BUILD_TYPE RelWithDebInfo)
endif()

find_package(PkgConfig REQUIRED)
pkg_check_modules(XCB REQUIRED IMPORTED_TARGET xcb xcb-xfixes xcb-res)
pkg_check_modules(WAYLAND REQUIRED IMPORTED_TARGET wayland-client)
pkg_check_modules(WAYLAND_SERVER REQUIRED IMPORTED_TARGET wayland-server) # for the tests only
find_program(WAYLAND_SCANNER wayland-scanner REQUIRED)

# The clipboard managers' protocol, as C.
set(DATA_CONTROL ${CMAKE_CURRENT_SOURCE_DIR}/../third_party/wayland-protocols/ext-data-control-v1.xml)
foreach(output client-protocol.h server-protocol.h protocol.c)
    string(REPLACE "client-protocol.h" "client-header" part ${output})
    string(REPLACE "server-protocol.h" "server-header" part ${part})
    string(REPLACE "protocol.c" "private-code" part ${part})
    set(output ${CMAKE_CURRENT_BINARY_DIR}/ext-data-control-v1-${output})
    add_custom_command(OUTPUT ${output} COMMAND ${WAYLAND_SCANNER} ${part} ${DATA_CONTROL} ${output}
        DEPENDS ${DATA_CONTROL} VERBATIM)
    list(APPEND DATA_CONTROL_FILES ${output})
endforeach()
add_library(data_control STATIC ${DATA_CONTROL_FILES})
target_include_directories(data_control PUBLIC ${CMAKE_CURRENT_BINARY_DIR})
target_link_libraries(data_control PUBLIC PkgConfig::WAYLAND)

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
    src/wayland_clipboard.cpp
    src/xkb_layout.cpp
    src/x11_clipboard.cpp)
# Only openvr.h: libopenvr_api.so is opened at run time (vr_keyboard.cpp).
target_include_directories(framebridge-agent PRIVATE ../third_party/openvr)
target_compile_options(framebridge-agent PRIVATE -Wall -Wextra)
target_link_libraries(framebridge-agent PRIVATE framebridge_protocol data_control PkgConfig::XCB ${CMAKE_DL_LIBS})

add_executable(framebridge-protocol-tests tests/protocol_tests.c)
target_link_libraries(framebridge-protocol-tests PRIVATE framebridge_protocol)
enable_testing()
add_test(NAME protocol COMMAND framebridge-protocol-tests)
add_executable(framebridge-battery-tests tests/battery_tests.cpp src/battery.cpp src/battery_watch.cpp
    src/sleep.cpp src/vr_keyboard.cpp)
target_include_directories(framebridge-battery-tests PRIVATE src ../third_party/openvr)
target_link_libraries(framebridge-battery-tests PRIVATE framebridge_protocol ${CMAKE_DL_LIBS})
add_test(NAME battery COMMAND framebridge-battery-tests)
add_executable(framebridge-clipboard-tests tests/clipboard_tests.cpp src/wayland_clipboard.cpp)
target_include_directories(framebridge-clipboard-tests PRIVATE src)
target_compile_options(framebridge-clipboard-tests PRIVATE -Wall -Wextra)
target_link_libraries(framebridge-clipboard-tests PRIVATE data_control PkgConfig::WAYLAND_SERVER)
add_test(NAME clipboard COMMAND framebridge-clipboard-tests)
add_executable(framebridge-console-tests tests/console_tests.cpp)
target_include_directories(framebridge-console-tests PRIVATE src)
add_test(NAME console COMMAND framebridge-console-tests)

install(TARGETS framebridge-agent RUNTIME DESTINATION bin)
