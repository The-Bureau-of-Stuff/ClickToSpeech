#pragma once

// Local, per-user (HKCU-only, no admin) self-registration for dev/testing before the MSIX
// manifest exists. DllRegisterServer/DllUnregisterServer are the classic regsvr32 contract.
HRESULT RegisterShellExtension();
HRESULT UnregisterShellExtension();
