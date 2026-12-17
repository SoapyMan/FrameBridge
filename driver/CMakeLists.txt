cmake_minimum_required(VERSION 3.24)
project(driver_framebridge VERSION 0.1.0 LANGUAGES CXX)

# FrameBridge's SteamVR driver (probe): one controller whose ray the PC's
# mouse aims. Built on the Frame against the openvr_driver.h SteamVR ships
# there; nothing is linked from SteamVR, which loads this module itself.
set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
if(NOT CMAKE_BUILD_TYPE)
    set(CMAKE_BUILD_TYPE RelWithDebInfo)
endif()
set(OPENVR_DRIVER_HEADERS "/opt/steamvr/tools/hellovr_vulkan_linux/src/openvr/headers"
    CACHE PATH "folder with openvr_driver.h")

add_library(driver_framebridge MODULE src/driver.cpp)
set_target_properties(driver_framebridge PROPERTIES PREFIX "" CXX_VISIBILITY_PRESET hidden)
target_include_directories(driver_framebridge PRIVATE "${OPENVR_DRIVER_HEADERS}")
target_compile_options(driver_framebridge PRIVATE -Wall -Wextra)
target_link_libraries(driver_framebridge PRIVATE pthread)
