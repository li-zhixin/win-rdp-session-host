cmake_minimum_required(VERSION 3.24)

project(WinRdpSessionHostNative LANGUAGES C CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

# Build Zydis as a static library so the offset finder ships as one executable.
set(ZYDIS_BUILD_SHARED_LIB OFF CACHE BOOL "" FORCE)
set(ZYDIS_BUILD_EXAMPLES OFF CACHE BOOL "" FORCE)
set(ZYDIS_BUILD_TOOLS OFF CACHE BOOL "" FORCE)
set(ZYDIS_BUILD_MAN OFF CACHE BOOL "" FORCE)
set(ZYDIS_BUILD_DOXYGEN OFF CACHE BOOL "" FORCE)
set(ZYDIS_BUILD_TESTS OFF CACHE BOOL "" FORCE)

add_subdirectory(
  "${CMAKE_CURRENT_SOURCE_DIR}/../deps/RDPWrapOffsetFinder/zydis"
  "${CMAKE_BINARY_DIR}/zydis"
)

set(RDPWRAP_SOURCE_DIR
  "${CMAKE_CURRENT_SOURCE_DIR}/../deps/rdpwrap/src-x86-x64-Fusix"
)

add_library(RdpWrap SHARED
  "${RDPWRAP_SOURCE_DIR}/dllmain.cpp"
  "${RDPWRAP_SOURCE_DIR}/IniFile.cpp"
  "${RDPWRAP_SOURCE_DIR}/RDPWrap.cpp"
  "${RDPWRAP_SOURCE_DIR}/stdafx.cpp"
  "${RDPWRAP_SOURCE_DIR}/Export.def"
)

target_include_directories(RdpWrap PRIVATE "${RDPWRAP_SOURCE_DIR}")
target_compile_definitions(RdpWrap PRIVATE
  WIN32
  _WINDOWS
  _USRDLL
  RDPWRAP_EXPORTS
  UNICODE
  _UNICODE
  WINDOWS_IGNORE_PACKING_MISMATCH
)
target_compile_options(RdpWrap PRIVATE
  /Zp1
  /MT
  /wd4819
)
set_target_properties(RdpWrap PROPERTIES
  OUTPUT_NAME "RDPWrap"
  MSVC_RUNTIME_LIBRARY "MultiThreaded"
)

set(OFFSET_FINDER_SOURCE_DIR
  "${CMAKE_CURRENT_SOURCE_DIR}/../deps/RDPWrapOffsetFinder"
)

# Upstream calls ExitProcess directly, which drops buffered stdout when the
# program is launched by a service or redirected by the management CLI.
file(
  READ
  "${OFFSET_FINDER_SOURCE_DIR}/RDPWrapOffsetFinder_nosym/RDPWrapOffsetFinder_nosym.cpp"
  OFFSET_FINDER_ORIGINAL_SOURCE
)
string(REPLACE "ExitProcess(" "ExitWithCode("
  OFFSET_FINDER_MAIN_SOURCE "${OFFSET_FINDER_ORIGINAL_SOURCE}"
)
string(CONCAT OFFSET_FINDER_MAIN_SOURCE [=[
#include <stdio.h>
#include <windows.h>

static void ExitWithCode(UINT code)
{
  fflush(NULL);
  ExitProcess(code);
}
]=] "${OFFSET_FINDER_MAIN_SOURCE}"
)
set(OFFSET_FINDER_MAIN_SOURCE_FILE
  "${CMAKE_CURRENT_BINARY_DIR}/RDPWrapOffsetFinder_main.cpp"
)
file(WRITE "${OFFSET_FINDER_MAIN_SOURCE_FILE}" "${OFFSET_FINDER_MAIN_SOURCE}")

add_executable(RDPWrapOffsetFinder
  "${OFFSET_FINDER_MAIN_SOURCE_FILE}"
  "${OFFSET_FINDER_SOURCE_DIR}/RDPWrapOffsetFinder/Patch.cpp"
  "${OFFSET_FINDER_SOURCE_DIR}/RDPWrapOffsetFinder/PatchARM64.cpp"
)

target_include_directories(RDPWrapOffsetFinder PRIVATE
  "${OFFSET_FINDER_SOURCE_DIR}/RDPWrapOffsetFinder"
  "${OFFSET_FINDER_SOURCE_DIR}/RDPWrapOffsetFinder_nosym"
  "${OFFSET_FINDER_SOURCE_DIR}/zydis/include"
  "${OFFSET_FINDER_SOURCE_DIR}/zydis/dependencies/zycore/include"
)
target_compile_options(RDPWrapOffsetFinder PRIVATE /MT /wd4819)
target_link_libraries(RDPWrapOffsetFinder PRIVATE Zydis)
set_target_properties(RDPWrapOffsetFinder PROPERTIES
  MSVC_RUNTIME_LIBRARY "MultiThreaded"
)
