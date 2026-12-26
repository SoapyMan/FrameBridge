cmake_minimum_required(VERSION 3.22)
project(framebridge-clipboard VERSION 0.7.0 LANGUAGES C CXX)

# The PC's clipboard for FrameBridge on Linux, with the agent's own code for
# the Frame's.
set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
if(NOT CMAKE_BUILD_TYPE)
    set(CMAKE_BUILD_TYPE RelWithDebInfo)
endif()

find_package(PkgConfig REQUIRED)
pkg_check_modules(XCB REQUIRED IMPORTED_TARGET xcb xcb-xfixes xcb-res)
pkg_check_modules(WAYLAND REQUIRED IMPORTED_TARGET wayland-client)
include(../../third_party/wayland-protocols/data_control.cmake)

set(AGENT ${CMAKE_CURRENT_SOURCE_DIR}/../../agent/src)
add_executable(framebridge-clipboard framebridge-clipboard.cpp ${AGENT}/wayland_clipboard.cpp ${AGENT}/x11_clipboard.cpp)
target_include_directories(framebridge-clipboard PRIVATE ${AGENT})
target_compile_options(framebridge-clipboard PRIVATE -Wall -Wextra)
target_link_libraries(framebridge-clipboard PRIVATE data_control PkgConfig::XCB)

# Next to FrameBridge, which starts it: cmake --install <build> --prefix <its folder>
install(TARGETS framebridge-clipboard RUNTIME DESTINATION .)

# Both change the clipboard of DISPLAY, so they get an X server of their own.
add_executable(framebridge-x11-clipboard-tests EXCLUDE_FROM_ALL tests/x11_tests.cpp ${AGENT}/x11_clipboard.cpp)
target_include_directories(framebridge-x11-clipboard-tests PRIVATE ${AGENT})
target_compile_options(framebridge-x11-clipboard-tests PRIVATE -Wall -Wextra)
target_link_libraries(framebridge-x11-clipboard-tests PRIVATE PkgConfig::XCB)
add_custom_target(check
    COMMAND env -u WAYLAND_DISPLAY xvfb-run -a $<TARGET_FILE:framebridge-x11-clipboard-tests>
    COMMAND env -u WAYLAND_DISPLAY xvfb-run -a python3 ${CMAKE_CURRENT_SOURCE_DIR}/tests/helper_test.py $<TARGET_FILE:framebridge-clipboard>
    DEPENDS framebridge-x11-clipboard-tests framebridge-clipboard VERBATIM)
