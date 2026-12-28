cmake_minimum_required(VERSION 3.20)
project(catcursorinput LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 23)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_AUTOMOC ON)

find_package(ECM 6.0 REQUIRED NO_MODULE)
list(APPEND CMAKE_MODULE_PATH "${ECM_MODULE_PATH}")
include(KDEInstallDirs)
include(KDECMakeSettings)
find_package(Qt6 REQUIRED COMPONENTS Core DBus Widgets)
find_package(KF6CoreAddons REQUIRED)
# KWin binary plugins must match the installed compositor's exact release.
find_package(KWin REQUIRED COMPONENTS kwin)
if(KWin_VERSION VERSION_LESS 6.3)
    message(FATAL_ERROR "Cat Cursor requires KWin 6.3 or newer.")
endif()

kcoreaddons_add_plugin(catcursorinput INSTALL_NAMESPACE "kwin/plugins")
target_sources(catcursorinput PRIVATE plugin.cpp)
target_link_libraries(catcursorinput PRIVATE KWin::kwin Qt6::Core Qt6::DBus Qt6::Widgets)
