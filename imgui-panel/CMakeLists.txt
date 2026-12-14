cmake_minimum_required(VERSION 3.21)
project(dxlog_imgui_panel LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

include(FetchContent)

# Dear ImGui: use a local checkout if given (-DIMGUI_DIR=C:/dev/imgui), else fetch a pinned release.
set(IMGUI_DIR "" CACHE PATH "Path to a Dear ImGui checkout (optional)")
if(NOT IMGUI_DIR)
  FetchContent_Declare(imgui
    GIT_REPOSITORY https://github.com/ocornut/imgui.git
    GIT_TAG v1.91.5
    GIT_SHALLOW TRUE)
  FetchContent_MakeAvailable(imgui)
  set(IMGUI_DIR ${imgui_SOURCE_DIR})
endif()

# nlohmann/json (header-only) for the bridge protocol.
FetchContent_Declare(json
  URL https://github.com/nlohmann/json/releases/download/v3.11.3/json.tar.xz)
FetchContent_MakeAvailable(json)

add_executable(dxlog_imgui_panel WIN32
  src/main.cpp
  src/bridge_client.cpp
  ${IMGUI_DIR}/imgui.cpp
  ${IMGUI_DIR}/imgui_draw.cpp
  ${IMGUI_DIR}/imgui_tables.cpp
  ${IMGUI_DIR}/imgui_widgets.cpp
  ${IMGUI_DIR}/backends/imgui_impl_win32.cpp
  ${IMGUI_DIR}/backends/imgui_impl_dx11.cpp)

target_include_directories(dxlog_imgui_panel PRIVATE ${IMGUI_DIR} ${IMGUI_DIR}/backends)
target_link_libraries(dxlog_imgui_panel PRIVATE nlohmann_json::nlohmann_json d3d11 dxgi ws2_32)
target_compile_definitions(dxlog_imgui_panel PRIVATE UNICODE _UNICODE WIN32_LEAN_AND_MEAN NOMINMAX)
