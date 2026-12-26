# The clipboard managers' protocol, as C, in the library data_control. Wants
# PkgConfig::WAYLAND (wayland-client).
find_program(WAYLAND_SCANNER wayland-scanner REQUIRED)
set(DATA_CONTROL ${CMAKE_CURRENT_LIST_DIR}/ext-data-control-v1.xml)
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
