cmake_minimum_required(VERSION 3.20)
project(cardboardxr_hmd LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

set(OPENVR_ROOT "" CACHE PATH "Optional path to local OpenVR SDK root (contains headers/openvr_driver.h)")

if(OPENVR_ROOT AND EXISTS "${OPENVR_ROOT}/headers/openvr_driver.h")
    set(OPENVR_INCLUDE_DIR "${OPENVR_ROOT}/headers")
elseif(EXISTS "${CMAKE_CURRENT_SOURCE_DIR}/third_party/openvr/headers/openvr_driver.h")
    set(OPENVR_INCLUDE_DIR "${CMAKE_CURRENT_SOURCE_DIR}/third_party/openvr/headers")
else()
    include(FetchContent)
    FetchContent_Declare(
        openvr
        GIT_REPOSITORY https://github.com/ValveSoftware/openvr.git
        GIT_TAG v2.5.1
        GIT_SHALLOW TRUE
    )
    FetchContent_MakeAvailable(openvr)
    set(OPENVR_INCLUDE_DIR "${openvr_SOURCE_DIR}/headers")
endif()

add_library(driver_cardboardxr_hmd SHARED
    src/driver_cardboardxr_hmd.cpp
    src/CardboardXrPackets.h
    src/CardboardXrUdpReceiver.h
    src/CardboardXrVideoProtocol.h
    src/CardboardXrVideoStreamer.h
)

target_include_directories(driver_cardboardxr_hmd PRIVATE
    "${CMAKE_CURRENT_SOURCE_DIR}/src"
    "${OPENVR_INCLUDE_DIR}"
)

if(WIN32)
    target_link_libraries(driver_cardboardxr_hmd PRIVATE ws2_32 d3d11 dxgi mfplat mfuuid ole32 winmm)
    set_target_properties(driver_cardboardxr_hmd PROPERTIES
        PREFIX ""
        OUTPUT_NAME "driver_cardboardxr_hmd"
        RUNTIME_OUTPUT_DIRECTORY_RELEASE "${CMAKE_CURRENT_SOURCE_DIR}/cardboardxr_hmd/bin/win64"
        RUNTIME_OUTPUT_DIRECTORY_DEBUG "${CMAKE_CURRENT_SOURCE_DIR}/cardboardxr_hmd/bin/win64"
    )
else()
    find_package(Threads REQUIRED)
    target_link_libraries(driver_cardboardxr_hmd PRIVATE Threads::Threads)
    if(APPLE)
        set(_LIB_SUBDIR "osx64")
    else()
        set(_LIB_SUBDIR "linux64")
    endif()
    set_target_properties(driver_cardboardxr_hmd PROPERTIES
        PREFIX ""
        OUTPUT_NAME "driver_cardboardxr_hmd"
        LIBRARY_OUTPUT_DIRECTORY "${CMAKE_CURRENT_SOURCE_DIR}/cardboardxr_hmd/bin/${_LIB_SUBDIR}"
    )
endif()

enable_testing()
add_executable(cardboardxr_tests tests/test_packets.cpp)
target_include_directories(cardboardxr_tests PRIVATE
    "${CMAKE_CURRENT_SOURCE_DIR}/src"
    "${CMAKE_CURRENT_SOURCE_DIR}/tests/mock_openvr"
)
add_test(NAME cardboardxr_tests COMMAND cardboardxr_tests)
