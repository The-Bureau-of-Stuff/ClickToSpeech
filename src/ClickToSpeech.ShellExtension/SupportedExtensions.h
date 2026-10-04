#pragma once

#include <algorithm>
#include <array>
#include <cwctype>
#include <string_view>

namespace ClickToSpeech::ShellExtension
{
    // The v1 formats of spec §4.2; .rtf and .epub are deferred (§8) and join here when their
    // extraction does. Must match the C# list once Core has one — a unit test will enforce it
    // (app-conventions.md → Shell extension).
    inline constexpr std::array<std::wstring_view, 4> SupportedExtensions =
    {
        L".txt", L".md", L".docx", L".pdf"
    };

    inline bool EqualsCaseInsensitive(std::wstring_view a, std::wstring_view b)
    {
        return a.size() == b.size() && std::equal(a.begin(), a.end(), b.begin(),
            [](wchar_t left, wchar_t right)
            {
                return std::towlower(left) == std::towlower(right);
            });
    }

    inline bool IsSupportedExtension(std::wstring_view extension)
    {
        for (std::wstring_view candidate : SupportedExtensions)
        {
            if (EqualsCaseInsensitive(candidate, extension))
            {
                return true;
            }
        }

        return false;
    }
}
