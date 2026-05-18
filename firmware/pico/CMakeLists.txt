cmake_minimum_required(VERSION 3.13)

set(CMAKE_C_STANDARD 11)
set(CMAKE_CXX_STANDARD 17)
set(CMAKE_EXPORT_COMPILE_COMMANDS ON)

set(PICO_BOARD pico CACHE STRING "Board type")

if(WIN32)
    set(USERHOME $ENV{USERPROFILE})
else()
    set(USERHOME $ENV{HOME})
endif()
set(sdkVersion 2.2.0)
set(toolchainVersion 15_2_Rel1)
set(picotoolVersion 2.2.0-a4)
set(picoVscode ${USERHOME}/.pico-sdk/cmake/pico-vscode.cmake)
set(picoPython ${USERHOME}/.pico-sdk/python/3.13.7/python.exe)
if (EXISTS ${picoPython} AND NOT Python3_EXECUTABLE)
    set(Python3_EXECUTABLE ${picoPython} CACHE FILEPATH "Python executable for Pico SDK")
endif()
if (EXISTS ${picoVscode})
    include(${picoVscode})
endif()

include(${CMAKE_CURRENT_LIST_DIR}/../../picofan_fw/pico_sdk_import.cmake)

project(pico-fan C CXX ASM)
pico_sdk_init()

add_executable(pico-fan
    src/main.cpp
    src/crc32.cpp
    src/fan_control.cpp
    src/led_status.cpp
    src/protocol.cpp
    src/pwm_outputs.cpp
    src/storage.cpp
    src/watchdog_wrap.cpp
)

target_include_directories(pico-fan PRIVATE include ${CMAKE_CURRENT_LIST_DIR})

pico_generate_pio_header(pico-fan ${CMAKE_CURRENT_LIST_DIR}/ws2812.pio)

pico_enable_stdio_usb(pico-fan 1)
pico_enable_stdio_uart(pico-fan 0)

target_link_libraries(pico-fan
    pico_stdlib
    hardware_clocks
    hardware_flash
    hardware_pio
    hardware_pwm
    hardware_sync
    hardware_watchdog
)

pico_set_program_name(pico-fan "pico-fan")
pico_set_program_version(pico-fan "0.1.0")
pico_add_extra_outputs(pico-fan)
