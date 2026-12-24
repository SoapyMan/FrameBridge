cmake_minimum_required(VERSION 3.24)
project(driver_framebridge VERSION 0.1.0 LANGUAGES CXX)

# FrameBridge's SteamVR driver: the mouse laser's controller and the virtual
# keyboard and mouse. Only openvr_driver.h is needed (third_party/openvr);
# nothing is linked from SteamVR, which loads this module itself.
set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
if(NOT CMAKE_BUILD_TYPE)
    set(CMAKE_BUILD_TYPE RelWithDebInfo)
endif()

# The agent's own uinput devices, built in here too (../agent/src).
add_library(driver_framebridge MODULE src/driver.cpp ../agent/src/uinput_sink.cpp ../agent/src/uinput_mouse.cpp)
set_target_properties(driver_framebridge PROPERTIES PREFIX "" CXX_VISIBILITY_PRESET hidden)
target_include_directories(driver_framebridge PRIVATE ../third_party/openvr ../agent/src)
target_compile_options(driver_framebridge PRIVATE -Wall -Wextra)
target_link_libraries(driver_framebridge PRIVATE pthread)
