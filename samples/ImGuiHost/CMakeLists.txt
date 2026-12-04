# SPDX-License-Identifier: Apache-2.0
cmake_minimum_required(VERSION 3.24)
project(StarlingImGuiHost LANGUAGES C CXX)

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

set(STARLING_LIB_DIR "${CMAKE_CURRENT_SOURCE_DIR}/bin" CACHE PATH
    "Folder that holds libStarling.Native.dylib and libwasmtime.dylib")

include(FetchContent)

set(GLFW_BUILD_DOCS OFF CACHE BOOL "" FORCE)
set(GLFW_BUILD_TESTS OFF CACHE BOOL "" FORCE)
set(GLFW_BUILD_EXAMPLES OFF CACHE BOOL "" FORCE)
set(GLFW_INSTALL OFF CACHE BOOL "" FORCE)
FetchContent_Declare(glfw
    GIT_REPOSITORY https://github.com/glfw/glfw.git
    GIT_TAG 3.4
    GIT_SHALLOW TRUE)
FetchContent_Declare(imgui
    GIT_REPOSITORY https://github.com/ocornut/imgui.git
    GIT_TAG v1.92.9b
    GIT_SHALLOW TRUE)
FetchContent_MakeAvailable(glfw imgui)

# Dear ImGui ships no CMake project.
add_library(imgui STATIC
    ${imgui_SOURCE_DIR}/imgui.cpp
    ${imgui_SOURCE_DIR}/imgui_draw.cpp
    ${imgui_SOURCE_DIR}/imgui_tables.cpp
    ${imgui_SOURCE_DIR}/imgui_widgets.cpp
    ${imgui_SOURCE_DIR}/backends/imgui_impl_glfw.cpp
    ${imgui_SOURCE_DIR}/backends/imgui_impl_opengl3.cpp)
target_include_directories(imgui PUBLIC ${imgui_SOURCE_DIR} ${imgui_SOURCE_DIR}/backends)
target_link_libraries(imgui PUBLIC glfw)

find_package(OpenGL REQUIRED)
find_package(Threads REQUIRED)

add_library(starling SHARED IMPORTED)
set_target_properties(starling PROPERTIES
    IMPORTED_LOCATION "${STARLING_LIB_DIR}/libStarling.Native.dylib")
target_include_directories(starling INTERFACE
    "${CMAKE_CURRENT_SOURCE_DIR}/../../src/Starling.Native")

set(STARLING_FONT_DIR "${CMAKE_CURRENT_SOURCE_DIR}/../MauiBrowser/Resources/Fonts" CACHE PATH
    "Folder that holds Geist-Variable.ttf and GeistMono-Variable.ttf")
get_filename_component(STARLING_FONT_DIR_ABSOLUTE "${STARLING_FONT_DIR}" ABSOLUTE)

add_executable(imguihost main.cpp engine.h icons.h)
target_compile_definitions(imguihost PRIVATE GL_SILENCE_DEPRECATION GLFW_INCLUDE_NONE
    STARLING_FONT_DIR="${STARLING_FONT_DIR_ABSOLUTE}")
target_link_libraries(imguihost PRIVATE imgui starling OpenGL::GL Threads::Threads)
