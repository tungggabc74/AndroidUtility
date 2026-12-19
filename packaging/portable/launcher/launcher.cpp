#ifndef UNICODE
#define UNICODE
#endif
#ifndef _UNICODE
#define _UNICODE
#endif

#include <windows.h>
#include <string>
#include <vector>

static std::wstring GetExecutableDirectory()
{
    std::vector<wchar_t> buffer(32768, L'\0');
    DWORD len = GetModuleFileNameW(nullptr, buffer.data(), static_cast<DWORD>(buffer.size()));
    if (len == 0 || len >= buffer.size())
    {
        return L"";
    }

    std::wstring fullPath(buffer.data(), len);
    size_t slash = fullPath.find_last_of(L"\\/");
    if (slash == std::wstring::npos)
    {
        return L"";
    }

    return fullPath.substr(0, slash);
}

int WINAPI wWinMain(HINSTANCE, HINSTANCE, PWSTR lpCmdLine, int)
{
    std::wstring rootDir = GetExecutableDirectory();
    if (rootDir.empty())
    {
        MessageBoxW(nullptr, L"Unable to determine application directory.", L"Android Utility", MB_OK | MB_ICONERROR);
        return 1;
    }

    std::wstring binDir = rootDir + L"\\bin";
    std::wstring targetExe = binDir + L"\\AndroidUtility.exe";

    DWORD attrs = GetFileAttributesW(targetExe.c_str());
    if (attrs == INVALID_FILE_ATTRIBUTES || (attrs & FILE_ATTRIBUTE_DIRECTORY) != 0)
    {
        std::wstring msg =
            L"Could not find the application payload at:\n" + targetExe +
            L"\n\nPlease extract the entire portable archive and keep the 'bin' folder alongside AndroidUtility.exe.";
        MessageBoxW(nullptr, msg.c_str(), L"Android Utility", MB_OK | MB_ICONERROR);
        return 2;
    }

    std::wstring commandLine = L"\"" + targetExe + L"\"";
    if (lpCmdLine != nullptr && *lpCmdLine != L'\0')
    {
        commandLine += L" ";
        commandLine += lpCmdLine;
    }

    std::vector<wchar_t> cmdBuf(commandLine.begin(), commandLine.end());
    cmdBuf.push_back(L'\0');

    STARTUPINFOW si = {};
    si.cb = sizeof(si);
    PROCESS_INFORMATION pi = {};

    BOOL ok = CreateProcessW(
        targetExe.c_str(),
        cmdBuf.data(),
        nullptr,
        nullptr,
        FALSE,
        0,
        nullptr,
        binDir.c_str(),
        &si,
        &pi);

    if (!ok)
    {
        DWORD err = GetLastError();
        std::wstring msg = L"Failed to launch Android Utility from 'bin\\AndroidUtility.exe' (Windows error " + std::to_wstring(err) + L").";
        MessageBoxW(nullptr, msg.c_str(), L"Android Utility", MB_OK | MB_ICONERROR);
        return static_cast<int>(err);
    }

    CloseHandle(pi.hThread);
    CloseHandle(pi.hProcess);
    return 0;
}
