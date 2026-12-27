cmake_minimum_required(VERSION 3.22.1)
project(voidforge_audio)
add_library(voidforge_audio SHARED voidforge_audio.cpp)
target_link_libraries(voidforge_audio log android m)
