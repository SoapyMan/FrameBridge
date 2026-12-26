cmake_minimum_required(VERSION 3.22)
project(framebridge-input VERSION 0.8.0 LANGUAGES CXX)

# The service that captures input for FrameBridge on Linux.
set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
if(NOT CMAKE_BUILD_TYPE)
    set(CMAKE_BUILD_TYPE RelWithDebInfo)
endif()

find_package(PkgConfig REQUIRED)
pkg_check_modules(INPUT REQUIRED IMPORTED_TARGET libinput libudev libsystemd)

add_executable(framebridge-input framebridge-input.cpp)
target_compile_options(framebridge-input PRIVATE -Wall -Wextra)
target_link_libraries(framebridge-input PRIVATE PkgConfig::INPUT)

# Needs the rights to /dev/uinput and to the virtual device it makes, so it is
# run by hand: python3 tests/service_test.py <framebridge-input>
