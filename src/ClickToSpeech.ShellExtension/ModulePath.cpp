#include "pch.h"
#include "ModulePath.h"

// Explorer loads this DLL in-proc, so GetModuleHandleExW against an address inside this module
// always resolves to it, not to the host process.
std::filesystem::path GetThisModulePath()
{
    HMODULE module = nullptr;
    GetModuleHandleExW(
        GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
        reinterpret_cast<LPCWSTR>(&GetThisModulePath),
        &module);

    wchar_t path[MAX_PATH];
    DWORD length = GetModuleFileNameW(module, path, static_cast<DWORD>(std::size(path)));
    return std::filesystem::path(std::wstring(path, length));
}
