#pragma once

// This DLL's own path. ExplorerCommand uses it to find the app exe beside it, and Registration to
// point InprocServer32 at the right file.
std::filesystem::path GetThisModulePath();
