# Builds manifoldc.dll from the source in manifold/, as part of an ordinary build of MoldKit. Nothing compiled is kept in the repo.
# Only what MoldKit calls is let out of it: see manifoldc.def.
cmake_minimum_required(VERSION 3.20)
cmake_policy(SET CMP0091 NEW)
project(moldkit_native LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_EXTENSIONS OFF)
# The C++ runtime goes inside, so nobody has to install it.
set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded")

set(MANIFOLD_VERSION_MAJOR 4)
set(MANIFOLD_VERSION_MINOR 0)
set(MANIFOLD_VERSION_PATCH 0)
set(MANIFOLD_VERSION "4.0.0")
set(MANIFOLD_VERSION_SUFFIX "")
configure_file(manifold/cmake/version.h.in ${CMAKE_BINARY_DIR}/include/manifold/version.h @ONLY)

file(GLOB sources CONFIGURE_DEPENDS manifold/src/*.cpp manifold/bindings/c/*.cpp)
add_library(manifoldc SHARED ${sources} manifoldc.def)
target_include_directories(manifoldc PRIVATE manifold/include manifold/src manifold/bindings/c manifold/bindings/c/include ${CMAKE_BINARY_DIR}/include)
# One thread: it is quick enough, and needs no other library.
target_compile_definitions(manifoldc PRIVATE MANIFOLD_PAR=-1)
# As Manifold's own build sets them. /fp:precise matters: the cutting relies on exact rounding.
target_compile_options(manifoldc PRIVATE /DNOMINMAX /bigobj /fp:precise /MP4 /W0)
