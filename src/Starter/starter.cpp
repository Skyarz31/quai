// The native start of Wander.exe.
//
// Wander is a .NET program: without the .NET 10 Desktop Runtime none of its own code can run, not even to say so. This small
// program is what Windows really starts. It takes the place of the SDK's "apphost" (same markers, same calls), so the published
// file stays a single Wander.exe:
//   1. it finds .NET and starts Wander in the same process: nothing more happens when .NET is there;
//   2. when .NET 10 is missing or damaged, it says so in a small window, downloads Microsoft's installer over HTTPS, checks that it
//      is signed by Microsoft, runs it (Windows asks for its authorization), then starts Wander.
// See docs/HOW-IT-WORKS.md.
#define UNICODE
#define _UNICODE
#define NOMINMAX
#include <windows.h>
#include <windowsx.h>
#include <shellapi.h>
#include <shlobj.h>
#include <winhttp.h>
#include <wintrust.h>
#include <softpub.h>
#include <mscat.h>
#include <dwmapi.h>
#include <objidl.h>
#include <algorithm>
#include <atomic>
#include <cmath>
#include <string>
#include <thread>
namespace Gdiplus { using std::min; using std::max; }
#include <gdiplus.h>
#define NETHOST_USE_AS_STATIC
#include <nethost.h>
#include "texts.h"
#pragma comment(lib, "user32") 
#pragma comment(lib, "gdi32")
#pragma comment(lib, "gdiplus")
#pragma comment(lib, "shell32")
#pragma comment(lib, "ole32")
#pragma comment(lib, "advapi32")
#pragma comment(lib, "winhttp")
#pragma comment(lib, "wintrust")
#pragma comment(lib, "crypt32")
#pragma comment(lib, "version")
#pragma comment(lib, "dwmapi")

using std::wstring;

// ---------------------------------------------------------------- what the .NET SDK writes in this file when Wander is built

// The SDK looks for this text and puts the name of Wander.dll in its place. It must be in the file only once.
#define NAME_PLACE "c3ab8ff13720e8ad9047dd39466b3c8974e592c2fa383d4a3960714caef0c4f2"
static volatile char g_app[1025] = NAME_PLACE;

// The first 8 bytes receive the place of the bundled files; the 32 others let the SDK find it (SHA-256 of ".net core bundle").
#pragma pack(push, 1)
static volatile struct { long long offset; unsigned char mark[32]; } g_bundle = { 0, {
    0x8b, 0x12, 0x02, 0xb9, 0x6a, 0x61, 0x20, 0x38, 0x72, 0x7b, 0x93, 0x02, 0x14, 0xd7, 0xa0, 0x32,
    0x13, 0xf5, 0xb9, 0xe6, 0xef, 0xae, 0x33, 0x18, 0xee, 0x3b, 0x2d, 0xce, 0x24, 0xb3, 0x6a, 0xae } };
#pragma pack(pop)

// ---------------------------------------------------------------- starting Wander

static const wchar_t* Download = L"https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe";   // always the latest 10.0
static const wchar_t* Page = L"https://dotnet.microsoft.com/download/dotnet/10.0";
static const wchar_t* Again = L"WANDER_NET_AGAIN";   // set for the start that follows an installation; never seen by Wander

static wstring g_exe, g_dir, g_errors;

static void __cdecl OnError(const wchar_t* line) { g_errors += line; g_errors += L"\n"; }

static wstring Parent(const wstring& p) { size_t i = p.find_last_of(L'\\'); return i == wstring::npos ? wstring() : p.substr(0, i); }

/// The answers of .NET's host that mean "not there, or a part of it is gone" (statuscode.h of dotnet/runtime).
static bool MeansMissing(int code)
{
    switch ((unsigned)code)
    {
        case 0x80008082: case 0x80008083: case 0x80008084:   // hostpolicy or hostfxr: missing or not readable
        case 0x80008087: case 0x80008088:                    // coreclr
        case 0x8000808b: case 0x8000808c:                    // a file listed by the framework
        case 0x80008096: return true;                        // no .NET 10 Desktop
    }
    return false;
}

/// Starts Wander in this process and gives its exit code. missing: .NET 10 is not there, Wander did not start.
static int Run(int argc, wchar_t** argv, bool& missing)
{
    missing = true;
    wchar_t fxr[2048]; size_t n = _countof(fxr);
    if (get_hostfxr_path(fxr, &n, nullptr) != 0) return 1;
    HMODULE h = LoadLibraryExW(fxr, nullptr, LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_DEFAULT_DIRS);
    if (!h) return 1;
    typedef void(__cdecl* writer)(const wchar_t*);
    auto setWriter = (writer(__cdecl*)(writer))GetProcAddress(h, "hostfxr_set_error_writer");
    if (setWriter) setWriter(OnError);

    char name[1025]; for (int i = 0; i < 1025; i++) name[i] = g_app[i];
    wchar_t wname[1025]; MultiByteToWideChar(CP_UTF8, 0, name, -1, wname, 1025);
    wstring app = g_dir + L"\\" + wname, root = Parent(Parent(Parent(Parent(fxr))));   // <root>\host\fxr\<version>\hostfxr.dll
    int code;
    long long offset = g_bundle.offset;
    if (offset)
    {
        auto f = (int(__cdecl*)(int, const wchar_t**, const wchar_t*, const wchar_t*, const wchar_t*, long long))GetProcAddress(h, "hostfxr_main_bundle_startupinfo");
        if (!f) return 1;
        code = f(argc, (const wchar_t**)argv, g_exe.c_str(), root.c_str(), app.c_str(), offset);
    }
    else
    {
        auto f = (int(__cdecl*)(int, const wchar_t**, const wchar_t*, const wchar_t*, const wchar_t*))GetProcAddress(h, "hostfxr_main_startupinfo");
        if (!f) return 1;
        code = f(argc, (const wchar_t**)argv, g_exe.c_str(), root.c_str(), app.c_str());
    }
    missing = MeansMissing(code);
    return code;
}

/// Starts Wander again with the same command line. A DOTNET_ROOT that leads nowhere is left out.
static bool StartAgain(const wchar_t* why)
{
    SetEnvironmentVariableW(L"DOTNET_ROOT", nullptr); SetEnvironmentVariableW(L"DOTNET_ROOT_X64", nullptr);
    SetEnvironmentVariableW(Again, why);
    STARTUPINFOW si = { sizeof(si) }; PROCESS_INFORMATION pi{};
    wstring cmd = GetCommandLineW();
    AllowSetForegroundWindow(ASFW_ANY);
    if (!CreateProcessW(g_exe.c_str(), &cmd[0], nullptr, nullptr, FALSE, 0, nullptr, nullptr, &si, &pi)) return false;
    CloseHandle(pi.hThread); CloseHandle(pi.hProcess);
    return true;
}

// ---------------------------------------------------------------- the settings of Wander, only read: its language

static int g_lang;

static void ReadSettings()
{
    wstring file;
    if (GetFileAttributesW((g_dir + L"\\portable.txt").c_str()) != INVALID_FILE_ATTRIBUTES) file = g_dir + L"\\data\\settings.json";
    else
    {
        PWSTR p = nullptr;
        if (SUCCEEDED(SHGetKnownFolderPath(FOLDERID_RoamingAppData, 0, nullptr, &p))) file = wstring(p) + L"\\Wander\\settings.json";
        CoTaskMemFree(p);
    }
    std::string lang;
    HANDLE h = CreateFileW(file.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr, OPEN_EXISTING, 0, nullptr);
    if (h != INVALID_HANDLE_VALUE)
    {
        std::string s(256 * 1024, 0); DWORD got = 0;
        ReadFile(h, &s[0], (DWORD)s.size(), &got, nullptr); CloseHandle(h); s.resize(got);
        size_t i = s.find("\"Language\"");
        if (i != std::string::npos && (i = s.find(':', i)) != std::string::npos && (i = s.find('"', i)) != std::string::npos)
        {
            size_t e = s.find('"', i + 1);
            if (e != std::string::npos && e - i < 20) lang = s.substr(i + 1, e - i - 1);
        }
    }
    wstring want(lang.begin(), lang.end());
    if (want.empty() || want == L"auto")
    {
        wchar_t b[LOCALE_NAME_MAX_LENGTH] = L"en"; LCIDToLocaleName(GetUserDefaultUILanguage(), b, _countof(b), 0); want = b;
        if (want.rfind(L"zh", 0) == 0) want = want == L"zh-TW" || want == L"zh-HK" || want == L"zh-MO" || want.rfind(L"zh-Hant", 0) == 0 ? L"zh-Hant" : L"zh-Hans";
    }
    for (int pass = 0; pass < 2; pass++)
        for (int i = 0; i < LanguageCount; i++)
        {
            wstring c = Texts[i][LangCode];
            if (pass == 0 ? _wcsicmp(c.c_str(), want.c_str()) == 0 : _wcsicmp(c.substr(0, 2).c_str(), want.substr(0, 2).c_str()) == 0) { g_lang = i; return; }
        }
}

static const wchar_t* T(int t) { return Texts[g_lang][t]; }

static bool g_before;   // .NET 10 was on this PC and is gone. Not so after an update from a Wander that used .NET 8: nothing was lost then.

/// True when Windows believes that a .NET 10 Desktop Runtime is installed.
static bool Listed()
{
    HKEY k;
    if (RegOpenKeyExW(HKEY_LOCAL_MACHINE, L"SOFTWARE\\dotnet\\Setup\\InstalledVersions\\x64\\sharedfx\\Microsoft.WindowsDesktop.App", 0, KEY_READ | KEY_WOW64_32KEY, &k) != ERROR_SUCCESS) return false;
    wchar_t name[256]; DWORD n = _countof(name); bool yes = false;
    for (DWORD i = 0; !yes && RegEnumValueW(k, i, name, &n, nullptr, nullptr, nullptr, nullptr) == ERROR_SUCCESS; i++, n = _countof(name)) yes = wcsncmp(name, L"10.0.", 5) == 0;
    RegCloseKey(k);
    return yes;
}

// ---------------------------------------------------------------- the installation, on its own thread

enum State { Downloading, Asking, Installing, Done, Failed };
static std::atomic<int> g_state{ Downloading }, g_error{ 0 };
static std::atomic<int> g_permille{ 0 };
static std::atomic<bool> g_cancel{ false };
static std::atomic<unsigned long> g_code{ 0 };
static HWND g_wnd;
static bool g_lost;   // installed a moment ago, but not found: Windows believes it is there, so it is repaired
static const UINT WM_STATE = WM_APP + 1;

static void Tell(State s, int error = 0, unsigned long code = 0) { g_error = error; g_code = code; g_state = s; PostMessageW(g_wnd, WM_STATE, 0, 0); }

struct Net { HINTERNET h = nullptr; ~Net() { if (h) WinHttpCloseHandle(h); } operator HINTERNET() const { return h; } };

/// Downloads to an open file. HTTPS only, redirections included.
static bool Fetch(const wchar_t* url, HANDLE out)
{
    URL_COMPONENTS u = { sizeof(u) }; wchar_t host[256], path[2048];
    u.lpszHostName = host; u.dwHostNameLength = _countof(host); u.lpszUrlPath = path; u.dwUrlPathLength = _countof(path);
    if (!WinHttpCrackUrl(url, 0, 0, &u) || u.nScheme != INTERNET_SCHEME_HTTPS) return false;
    Net s, c, r;
    s.h = WinHttpOpen(L"Wander", WINHTTP_ACCESS_TYPE_AUTOMATIC_PROXY, nullptr, nullptr, 0);   // no machine or user identifier
    if (!s) return false;
    WinHttpSetTimeouts(s, 15000, 15000, 30000, 30000);
    c.h = WinHttpConnect(s, host, u.nPort, 0);
    if (!c) return false;
    r.h = WinHttpOpenRequest(c, L"GET", path, nullptr, WINHTTP_NO_REFERER, WINHTTP_DEFAULT_ACCEPT_TYPES, WINHTTP_FLAG_SECURE);
    if (!r) return false;
    DWORD policy = WINHTTP_OPTION_REDIRECT_POLICY_DISALLOW_HTTPS_TO_HTTP;
    WinHttpSetOption(r, WINHTTP_OPTION_REDIRECT_POLICY, &policy, sizeof(policy));
    if (!WinHttpSendRequest(r, WINHTTP_NO_ADDITIONAL_HEADERS, 0, nullptr, 0, 0, 0) || !WinHttpReceiveResponse(r, nullptr)) return false;
    DWORD status = 0, size = sizeof(status);
    if (!WinHttpQueryHeaders(r, WINHTTP_QUERY_STATUS_CODE | WINHTTP_QUERY_FLAG_NUMBER, nullptr, &status, &size, nullptr) || status != 200) return false;
    DWORD total = 0; size = sizeof(total);
    WinHttpQueryHeaders(r, WINHTTP_QUERY_CONTENT_LENGTH | WINHTTP_QUERY_FLAG_NUMBER, nullptr, &total, &size, nullptr);
    if (total > 500u * 1024 * 1024) return false;
    static char buf[128 * 1024]; unsigned long long done = 0; DWORD got;
    while (WinHttpReadData(r, buf, sizeof(buf), &got))
    {
        if (g_cancel) return false;
        if (got == 0) return done > 0 && (total == 0 || done == total);
        DWORD w;
        if (!WriteFile(out, buf, got, &w, nullptr) || w != got || (done += got) > 500ull * 1024 * 1024) return false;
        if (total) g_permille = (int)(done * 1000 / total);
    }
    return false;
}

/// True when the open file carries a valid signature of Microsoft (the signer's name, and a chain that ends at Microsoft's own root).
static bool FromMicrosoft(const wstring& path, HANDLE file)
{
    WINTRUST_FILE_INFO fi = { sizeof(fi) }; fi.pcwszFilePath = path.c_str(); fi.hFile = file;
    WINTRUST_DATA d = { sizeof(d) };
    d.dwUIChoice = WTD_UI_NONE; d.fdwRevocationChecks = WTD_REVOKE_NONE; d.dwUnionChoice = WTD_CHOICE_FILE; d.pFile = &fi; d.dwStateAction = WTD_STATEACTION_VERIFY;
    GUID action = WINTRUST_ACTION_GENERIC_VERIFY_V2;
    bool ok = WinVerifyTrust((HWND)INVALID_HANDLE_VALUE, &action, &d) == ERROR_SUCCESS;
    if (ok)
    {
        ok = false;
        CRYPT_PROVIDER_DATA* data = WTHelperProvDataFromStateData(d.hWVTStateData);
        CRYPT_PROVIDER_SGNR* signer = data ? WTHelperGetProvSignerFromChain(data, 0, FALSE, 0) : nullptr;
        CRYPT_PROVIDER_CERT* cert = signer ? WTHelperGetProvCertFromChain(signer, 0) : nullptr;
        if (cert && signer->pChainContext)
        {
            wchar_t org[256] = L""; char oid[] = szOID_ORGANIZATION_NAME;
            CertGetNameStringW(cert->pCert, CERT_NAME_ATTR_TYPE, 0, oid, org, _countof(org));
            CERT_CHAIN_POLICY_PARA para = { sizeof(para) }; CERT_CHAIN_POLICY_STATUS st = { sizeof(st) };
            para.dwFlags = MICROSOFT_ROOT_CERT_CHAIN_POLICY_CHECK_APPLICATION_ROOT_FLAG;
            ok = wcscmp(org, L"Microsoft Corporation") == 0
                && CertVerifyCertificateChainPolicy(CERT_CHAIN_POLICY_MICROSOFT_ROOT, signer->pChainContext, &para, &st) && st.dwError == 0;
        }
    }
    d.dwStateAction = WTD_STATEACTION_CLOSE; WinVerifyTrust((HWND)INVALID_HANDLE_VALUE, &action, &d);
    return ok;
}

/// True when Windows believes that this version of .NET is installed (its files were deleted by hand): it is repaired, not installed.
static bool Registered(const wstring& installer)
{
    DWORD z, n = GetFileVersionInfoSizeW(installer.c_str(), &z); if (!n) return false;
    std::string b(n, 0); VS_FIXEDFILEINFO* f; UINT l;
    if (!GetFileVersionInfoW(installer.c_str(), 0, n, &b[0]) || !VerQueryValueW(&b[0], L"\\", (void**)&f, &l)) return false;
    wstring v = std::to_wstring(HIWORD(f->dwFileVersionMS)) + L"." + std::to_wstring(LOWORD(f->dwFileVersionMS)) + L"." + std::to_wstring(HIWORD(f->dwFileVersionLS));
    return RegGetValueW(HKEY_LOCAL_MACHINE, L"SOFTWARE\\dotnet\\Setup\\InstalledVersions\\x64\\sharedfx\\Microsoft.WindowsDesktop.App", v.c_str(),
        RRF_RT_ANY | RRF_SUBKEY_WOW6432KEY, nullptr, nullptr, nullptr) == ERROR_SUCCESS;
}

/// True when the .NET 10 Desktop Runtime is where Windows looks for it. Microsoft's installer can answer "done" without putting back
/// files that were deleted by hand (seen when .NET came with Visual Studio or an SDK): a second pass then repairs them.
static bool Found()
{
    wchar_t fxr[2048]; size_t n = _countof(fxr);
    if (get_hostfxr_path(fxr, &n, nullptr) != 0) return false;
    wstring dir = Parent(Parent(Parent(Parent(fxr)))) + L"\\shared\\Microsoft.WindowsDesktop.App\\";
    WIN32_FIND_DATAW f; HANDLE h = FindFirstFileW((dir + L"10.0.*").c_str(), &f); bool found = false;
    if (h == INVALID_HANDLE_VALUE) return false;
    do found = GetFileAttributesW((dir + f.cFileName + L"\\PresentationFramework.dll").c_str()) != INVALID_FILE_ATTRIBUTES; while (!found && FindNextFileW(h, &f));
    FindClose(h);
    return found;
}

/// Runs Microsoft's installer with administrator rights (Windows asks) and waits for it. Gives 0 when it succeeded.
static unsigned long RunInstaller(const wstring& file, const wstring& dir, bool repair, bool& refused)
{
    Tell(Asking);
    SHELLEXECUTEINFOW x = { sizeof(x) };
    x.fMask = SEE_MASK_NOCLOSEPROCESS | SEE_MASK_NOASYNC | SEE_MASK_FLAG_NO_UI; x.hwnd = g_wnd; x.lpVerb = L"runas"; x.lpFile = file.c_str();
    x.lpParameters = repair ? L"/repair /quiet /norestart" : L"/install /quiet /norestart"; x.lpDirectory = dir.c_str(); x.nShow = SW_HIDE;
#ifdef STARTER_TEST   // the test build does everything but this step: see docs/HOW-IT-WORKS.md
    Sleep(2500); Tell(Installing); Sleep(2500); refused = false; return 0;
#else
    if (!ShellExecuteExW(&x)) { unsigned long e = GetLastError(); refused = e == ERROR_CANCELLED; return e ? e : 1; }
    Tell(Installing);
    DWORD code = 1;
    if (x.hProcess) { WaitForSingleObject(x.hProcess, INFINITE); GetExitCodeProcess(x.hProcess, &code); CloseHandle(x.hProcess); }
    refused = code == ERROR_INSTALL_USEREXIT;
    return code == ERROR_SUCCESS_REBOOT_REQUIRED || code == ERROR_SUCCESS_REBOOT_INITIATED || code == ERROR_PRODUCT_VERSION ? 0 : code;
#endif
}

static void Install()
{
    CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
    wchar_t tmp[MAX_PATH]; GetTempPathW(_countof(tmp), tmp);
    GUID g; CoCreateGuid(&g); wchar_t id[40]; StringFromGUID2(g, id, 40);
    wstring dir = wstring(tmp) + L"Wander-NET10-" + wstring(id + 1, 36), file = dir + L"\\windowsdesktop-runtime-win-x64.exe";
    CreateDirectoryW(dir.c_str(), nullptr);
    HANDLE out = CreateFileW(file.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_NEW, FILE_ATTRIBUTE_NORMAL, nullptr);
    bool got = out != INVALID_HANDLE_VALUE && Fetch(Download, out);
    if (out != INVALID_HANDLE_VALUE) CloseHandle(out);
    // From here to the end of the installation the file stays open: nobody can change it between the check and its start.
    HANDLE held = got ? CreateFileW(file.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, 0, nullptr) : INVALID_HANDLE_VALUE;
    if (g_cancel) { }
    else if (held == INVALID_HANDLE_VALUE) Tell(Failed, ErrDownload);
    else if (!FromMicrosoft(file, held)) Tell(Failed, ErrSignature);
    else
    {
        bool refused = false, repair = g_lost || Registered(file);
        unsigned long code = RunInstaller(file, dir, repair, refused);
        if (code == 0 && !Found()) code = RunInstaller(file, dir, true, refused);
        if (code == 0) Tell(Done); else Tell(Failed, refused ? ErrRefused : ErrInstaller, code);
    }
    if (held != INVALID_HANDLE_VALUE) CloseHandle(held);
    DeleteFileW(file.c_str()); RemoveDirectoryW(dir.c_str());
    CoUninitialize();
}

// ---------------------------------------------------------------- the window

static const int IdMain = IDOK, IdClose = IDCANCEL, IdPage = 100;
static HWND g_title, g_text, g_main, g_close, g_page;
static HFONT g_fTitle, g_fText;
static HBRUSH g_back;
static bool g_dark, g_done;
static double g_shown, g_wave;
static std::thread g_work;
static COLORREF g_cBack, g_cText, g_cMuted, g_cLine, g_cButton;
static const COLORREF Accent = RGB(0x3a, 0x5f, 0xcd);

static int Px(int v) { return MulDiv(v, (int)GetDpiForWindow(g_wnd), 96); }

static void Fonts()
{
    if (g_fTitle) { DeleteObject(g_fTitle); DeleteObject(g_fText); }
    g_fTitle = CreateFontW(-Px(17), 0, 0, 0, FW_SEMIBOLD, 0, 0, 0, DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, 0, L"Segoe UI");
    g_fText = CreateFontW(-Px(14), 0, 0, 0, FW_NORMAL, 0, 0, 0, DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, 0, L"Segoe UI");
    SendMessageW(g_title, WM_SETFONT, (WPARAM)g_fTitle, 0);
    for (HWND h : { g_text, g_main, g_close, g_page }) SendMessageW(h, WM_SETFONT, (WPARAM)g_fText, 0);
}

static int TextHeight(HFONT f, const wchar_t* s, int width)
{
    HDC dc = GetDC(g_wnd); auto old = SelectObject(dc, f); RECT r = { 0, 0, width, 0 };
    DrawTextW(dc, s, -1, &r, DT_CALCRECT | DT_WORDBREAK | DT_NOPREFIX); SelectObject(dc, old); ReleaseDC(g_wnd, dc);
    return r.bottom;
}

static int ButtonWidth(HWND h)
{
    wchar_t s[128]; GetWindowTextW(h, s, 128);
    HDC dc = GetDC(g_wnd); auto old = SelectObject(dc, g_fText); SIZE z; GetTextExtentPoint32W(dc, s, (int)wcslen(s), &z); SelectObject(dc, old); ReleaseDC(g_wnd, dc);
    return std::max(Px(96), (int)z.cx + Px(32));
}

static RECT g_bar;

static void Fill()
{
    int s = g_state; bool failed = s == Failed;
    wchar_t text[600];
    const wchar_t* t = s == Downloading ? T(g_before ? TextAgain : TextFirst) : s == Asking ? T(TextAsk) : s == Failed ? T(g_error) : T(TextInstall);
    if (s == Failed && g_error == ErrInstaller) swprintf_s(text, t, (unsigned long)g_code); else wcscpy_s(text, t);
    const wchar_t* title = failed && g_error != ErrStill ? T(TitleFailed) : failed ? T(TitleFirst) : T(g_before ? TitleAgain : TitleFirst);
    SetWindowTextW(g_title, title); SetWindowTextW(g_text, text);
    SetWindowTextW(g_main, T(BtnRetry)); SetWindowTextW(g_page, T(BtnPage)); SetWindowTextW(g_close, T(failed ? BtnClose : BtnCancel));
    // size and places: the text decides of the height
    int w = Px(460), m = Px(22), x = m + Px(40) + Px(14), tw = w - x - m, y = m;
    int h1 = TextHeight(g_fTitle, title, tw), h2 = TextHeight(g_fText, text, tw);
    SetWindowPos(g_title, nullptr, x, y, tw, h1, SWP_NOZORDER); y += h1 + Px(6);
    SetWindowPos(g_text, nullptr, x, y, tw, h2, SWP_NOZORDER); y += h2 + Px(16);
    g_bar = { x, y, x + tw, y + Px(6) };
    if (!failed) y += Px(6) + Px(18); else y += Px(4);
    int bh = Px(32), right = w - m;
    ShowWindow(g_main, failed ? SW_SHOW : SW_HIDE); ShowWindow(g_page, failed ? SW_SHOW : SW_HIDE);
    bool canStop = s == Downloading || failed;   // Microsoft's installer is not interrupted halfway
    ShowWindow(g_close, canStop ? SW_SHOW : SW_HIDE);
    for (HWND b : { g_close, g_main, g_page })
    {
        if (b != g_close && !failed) continue;
        int bw = ButtonWidth(b); SetWindowPos(b, nullptr, right - bw, y, bw, bh, SWP_NOZORDER); right -= bw + Px(8);
    }
    y += bh + Px(16);
    EnableMenuItem(GetSystemMenu(g_wnd, FALSE), SC_CLOSE, canStop ? MF_ENABLED : MF_GRAYED);
    RECT r = { 0, 0, w, y }; AdjustWindowRectExForDpi(&r, GetWindowLongW(g_wnd, GWL_STYLE), FALSE, GetWindowLongW(g_wnd, GWL_EXSTYLE), GetDpiForWindow(g_wnd));
    SetWindowPos(g_wnd, nullptr, 0, 0, r.right - r.left, r.bottom - r.top, SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE);
    if (failed) SetFocus(g_main);
    InvalidateRect(g_wnd, nullptr, TRUE);
}

static void Round(Gdiplus::Graphics& g, Gdiplus::Brush& b, float x, float y, float w, float h, float r)
{
    if (w <= 0) return;
    r = std::min(r, std::min(w, h) / 2);
    Gdiplus::GraphicsPath p; float d = r * 2;
    p.AddArc(x, y, d, d, 180, 90); p.AddArc(x + w - d, y, d, d, 270, 90); p.AddArc(x + w - d, y + h - d, d, d, 0, 90); p.AddArc(x, y + h - d, d, d, 90, 90); p.CloseFigure();
    g.FillPath(&b, &p);
}

static Gdiplus::Color C(COLORREF c, int a = 255) { return Gdiplus::Color((BYTE)a, GetRValue(c), GetGValue(c), GetBValue(c)); }

static void Paint(HDC dc)
{
    RECT c; GetClientRect(g_wnd, &c); FillRect(dc, &c, g_back);
    HICON icon = (HICON)LoadImageW(GetModuleHandleW(nullptr), MAKEINTRESOURCEW(32512), IMAGE_ICON, Px(40), Px(40), LR_DEFAULTCOLOR);
    if (icon) { DrawIconEx(dc, Px(22), Px(22), icon, Px(40), Px(40), 0, nullptr, DI_NORMAL); DestroyIcon(icon); }
    if (g_state == Failed) return;
    Gdiplus::Graphics g(dc); g.SetSmoothingMode(Gdiplus::SmoothingModeAntiAlias);
    float x = (float)g_bar.left, y = (float)g_bar.top, w = (float)(g_bar.right - g_bar.left), h = (float)(g_bar.bottom - g_bar.top);
    Gdiplus::SolidBrush line(C(g_cLine)), acc(C(Accent)); Round(g, line, x, y, w, h, h / 2);
    if (g_state == Downloading) Round(g, acc, x, y, std::max(h, w * (float)g_shown), h, h / 2);
    else
    {
        // length unknown: a light that goes from one end to the other
        float l = w * .32f, p = (float)(g_wave - std::floor(g_wave)) * (w + l) - l, a = std::max(0.f, p), b = std::min(w, p + l);
        Round(g, acc, x + a, y, b - a, h, h / 2);
    }
}

static void DrawButton(DRAWITEMSTRUCT* d)
{
    bool main = d->CtlID == IdMain, hot = GetPropW(d->hwndItem, L"hot") != nullptr, down = d->itemState & ODS_SELECTED;
    RECT r = d->rcItem; FillRect(d->hDC, &r, g_back);
    {
        Gdiplus::Graphics g(d->hDC); g.SetSmoothingMode(Gdiplus::SmoothingModeAntiAlias);
        Gdiplus::SolidBrush b(C(main ? Accent : g_cButton)), over(C(g_dark || main ? RGB(255, 255, 255) : 0, down ? 40 : hot ? 22 : 0)), ring(C(g_cText));
        float w = (float)r.right, h = (float)r.bottom, k = (float)Px(8);
        if ((d->itemState & ODS_FOCUS) && !(d->itemState & ODS_NOFOCUSRECT)) { Round(g, ring, 0, 0, w, h, k); Gdiplus::SolidBrush bk(C(g_cBack)); float o = (float)Px(2); Round(g, bk, o, o, w - 2 * o, h - 2 * o, k - o); Round(g, b, o * 1.5f, o * 1.5f, w - 3 * o, h - 3 * o, k - o); }
        else Round(g, b, 0, 0, w, h, k);
        Round(g, over, 0, 0, w, h, k);
    }
    wchar_t s[128]; GetWindowTextW(d->hwndItem, s, 128);
    SetBkMode(d->hDC, TRANSPARENT); SetTextColor(d->hDC, main ? RGB(255, 255, 255) : g_cText); SelectObject(d->hDC, g_fText);
    DrawTextW(d->hDC, s, -1, &r, DT_CENTER | DT_VCENTER | DT_SINGLELINE | DT_NOPREFIX);
}

static void Begin()
{
    if (g_work.joinable()) g_work.join();
    g_cancel = false; g_permille = 0; g_shown = 0; g_error = 0; g_state = Downloading;
    Fill();
    g_work = std::thread(Install);
}

static LRESULT CALLBACK WndProc(HWND h, UINT m, WPARAM w, LPARAM l)
{
    switch (m)
    {
        case WM_STATE:
            if (g_state == Done) { g_done = true; DestroyWindow(h); return 0; }
            Fill(); return 0;
        case WM_TIMER:
        {
            double to = g_permille / 1000.0; g_shown += (to - g_shown) * .18; g_wave += .011;
            if (g_state != Failed) InvalidateRect(h, &g_bar, FALSE);
            return 0;
        }
        case WM_ERASEBKGND: return 1;
        case WM_PAINT:
        {
            PAINTSTRUCT ps; HDC dc = BeginPaint(h, &ps); RECT c; GetClientRect(h, &c);
            HDC mem = CreateCompatibleDC(dc); HBITMAP b = CreateCompatibleBitmap(dc, c.right, c.bottom); auto old = SelectObject(mem, b);
            Paint(mem); BitBlt(dc, 0, 0, c.right, c.bottom, mem, 0, 0, SRCCOPY);
            SelectObject(mem, old); DeleteObject(b); DeleteDC(mem); EndPaint(h, &ps); return 0;
        }
        case WM_CTLCOLORSTATIC:
            SetBkMode((HDC)w, TRANSPARENT); SetTextColor((HDC)w, (HWND)l == g_title ? g_cText : g_cMuted); return (LRESULT)g_back;
        case WM_DRAWITEM: DrawButton((DRAWITEMSTRUCT*)l); return TRUE;
        case WM_DPICHANGED: { auto r = (RECT*)l; SetWindowPos(h, nullptr, r->left, r->top, r->right - r->left, r->bottom - r->top, SWP_NOZORDER | SWP_NOACTIVATE); Fonts(); Fill(); return 0; }
        case WM_COMMAND:
            if (LOWORD(w) == IdMain && g_state == Failed) Begin();
            else if (LOWORD(w) == IdPage) ShellExecuteW(h, L"open", Page, nullptr, nullptr, SW_SHOWNORMAL);
            else if (LOWORD(w) == IdClose) SendMessageW(h, WM_CLOSE, 0, 0);
            return 0;
        case WM_CLOSE:
            if (g_state == Asking || g_state == Installing) return 0;
            g_cancel = true; DestroyWindow(h); return 0;
        case WM_DESTROY: PostQuitMessage(0); return 0;
    }
    return DefWindowProcW(h, m, w, l);
}

static WNDPROC g_button;
static LRESULT CALLBACK HotButton(HWND h, UINT m, WPARAM w, LPARAM l)
{
    if (m == WM_MOUSEMOVE && !GetPropW(h, L"hot")) { SetPropW(h, L"hot", (HANDLE)1); TRACKMOUSEEVENT t = { sizeof(t), TME_LEAVE, h, 0 }; TrackMouseEvent(&t); InvalidateRect(h, nullptr, FALSE); }
    if (m == WM_MOUSELEAVE) { RemovePropW(h, L"hot"); InvalidateRect(h, nullptr, FALSE); }
    if (m == WM_SETCURSOR) { SetCursor(LoadCursorW(nullptr, IDC_HAND)); return TRUE; }
    return CallWindowProcW(g_button, h, m, w, l);
}

static BOOL CALLBACK OtherScreen(HMONITOR m, HDC, LPRECT, LPARAM p)
{
    MONITORINFO i = { sizeof(i) }; GetMonitorInfoW(m, &i);
    if (i.dwFlags & MONITORINFOF_PRIMARY) return TRUE;
    *(HMONITOR*)p = m; return FALSE;
}

/// Shows the window until .NET is installed (true) or the user gives up (false). error: starts with that message instead of the download.
static bool Repair(int error, bool second)
{
    Gdiplus::GdiplusStartupInput gi; ULONG_PTR token; Gdiplus::GdiplusStartup(&token, &gi, nullptr);
    DWORD light = 1, size = sizeof(light);
    RegGetValueW(HKEY_CURRENT_USER, L"Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize", L"AppsUseLightTheme", RRF_RT_REG_DWORD, nullptr, &light, &size);
    g_dark = !light;
    g_cBack = g_dark ? RGB(32, 32, 36) : RGB(255, 255, 255); g_cText = g_dark ? RGB(244, 244, 246) : RGB(28, 28, 32); g_cMuted = g_dark ? RGB(190, 190, 198) : RGB(84, 84, 94);
    g_cLine = g_dark ? RGB(62, 62, 70) : RGB(226, 230, 242); g_cButton = g_dark ? RGB(54, 54, 60) : RGB(236, 239, 247);
    g_back = CreateSolidBrush(g_cBack);

    HINSTANCE inst = GetModuleHandleW(nullptr);
    WNDCLASSEXW wc = { sizeof(wc) }; wc.lpfnWndProc = WndProc; wc.hInstance = inst; wc.lpszClassName = L"WanderStarter"; wc.hCursor = LoadCursorW(nullptr, IDC_ARROW);
    wc.hIcon = LoadIconW(inst, MAKEINTRESOURCEW(32512)); wc.hbrBackground = g_back; RegisterClassExW(&wc);
    POINT at{}; GetCursorPos(&at); HMONITOR mon = MonitorFromPoint(at, MONITOR_DEFAULTTOPRIMARY);
    if (second) EnumDisplayMonitors(nullptr, nullptr, OtherScreen, (LPARAM)&mon);
    MONITORINFO mi = { sizeof(mi) }; GetMonitorInfoW(mon, &mi);
    g_wnd = CreateWindowExW(WS_EX_APPWINDOW, wc.lpszClassName, L"Wander", WS_POPUP | WS_CAPTION | WS_SYSMENU | WS_MINIMIZEBOX | WS_CLIPCHILDREN, mi.rcWork.left + 50, mi.rcWork.top + 50, 100, 100, nullptr, nullptr, inst, nullptr);
    BOOL dark = g_dark; DwmSetWindowAttribute(g_wnd, 20 /*DWMWA_USE_IMMERSIVE_DARK_MODE*/, &dark, sizeof(dark)); DwmSetWindowAttribute(g_wnd, 35 /*DWMWA_CAPTION_COLOR*/, &g_cBack, sizeof(g_cBack));
    g_title = CreateWindowExW(0, L"STATIC", L"", WS_CHILD | WS_VISIBLE | SS_NOPREFIX, 0, 0, 0, 0, g_wnd, nullptr, inst, nullptr);
    g_text = CreateWindowExW(0, L"STATIC", L"", WS_CHILD | WS_VISIBLE | SS_NOPREFIX, 0, 0, 0, 0, g_wnd, nullptr, inst, nullptr);
    auto button = [&](int id) { HWND b = CreateWindowExW(0, L"BUTTON", L"", WS_CHILD | WS_TABSTOP | BS_OWNERDRAW, 0, 0, 0, 0, g_wnd, (HMENU)(INT_PTR)id, inst, nullptr); g_button = (WNDPROC)SetWindowLongPtrW(b, GWLP_WNDPROC, (LONG_PTR)HotButton); return b; };
    g_page = button(IdPage); g_main = button(IdMain); g_close = button(IdClose);
    SendMessageW(g_wnd, WM_CHANGEUISTATE, MAKEWPARAM(UIS_SET, UISF_HIDEFOCUS), 0);   // the focus ring shows once the keyboard is used
    Fonts();
    g_lost = error == ErrStill;
    if (error) { g_error = error; g_state = Failed; Fill(); } else Begin();
    RECT r; GetWindowRect(g_wnd, &r);
    SetWindowPos(g_wnd, nullptr, (mi.rcWork.left + mi.rcWork.right - (r.right - r.left)) / 2, (mi.rcWork.top + mi.rcWork.bottom - (r.bottom - r.top)) / 2, 0, 0, SWP_NOSIZE | SWP_NOZORDER);
    ShowWindow(g_wnd, SW_SHOWNORMAL); SetForegroundWindow(g_wnd);
    SetTimer(g_wnd, 1, 15, nullptr);
    MSG m;
    while (GetMessageW(&m, nullptr, 0, 0) > 0)
        if (!IsWindow(g_wnd) || !IsDialogMessageW(g_wnd, &m)) { TranslateMessage(&m); DispatchMessageW(&m); }
    if (g_work.joinable()) g_work.join();
    Gdiplus::GdiplusShutdown(token);
    return g_done;
}

// ---------------------------------------------------------------- the start

int wmain(int argc, wchar_t** argv)
{
    wchar_t exe[32768]; GetModuleFileNameW(nullptr, exe, _countof(exe)); g_exe = exe; g_dir = Parent(g_exe);
    wchar_t why[16] = L""; GetEnvironmentVariableW(Again, why, _countof(why));
    SetEnvironmentVariableW(Again, nullptr);

    bool missing = false; int code = 1;
#ifdef STARTER_TEST
    if (GetEnvironmentVariableW(L"STARTER_TEST_MISSING", nullptr, 0) && !why[0]) missing = true; else
#endif
    code = Run(argc, argv, missing);
    if (!missing)
    {
        if (((unsigned)code & 0xFFFFFF00) == 0x80008000 && !g_errors.empty()) MessageBoxW(nullptr, g_errors.c_str(), L"Wander", MB_ICONERROR);   // .NET is there but could not start Wander: its own words
        return code;
    }

    // The tasks without a window (administrator companion, cleanup, watchdog…) stay silent: the next normal start repairs.
    bool second = false;
    static const wchar_t* silent[] = { L"--admin-delete", L"--admin-companion", L"--start-companion", L"--install-companion", L"--remove-companion", L"--give-back",
        L"--time-menu", L"--cleanup", L"--repair-folder-handler", L"--terminus-test", L"--install-version" };
    for (int i = 1; i < argc; i++)
    {
        for (auto s : silent) if (wcscmp(argv[i], s) == 0) return code ? code : 1;
        if (wcscmp(argv[i], L"--secondary") == 0) second = true;
    }

    // A DOTNET_ROOT variable of the session that leads elsewhere: try without it first.
    if (!why[0] && (GetEnvironmentVariableW(L"DOTNET_ROOT", nullptr, 0) || GetEnvironmentVariableW(L"DOTNET_ROOT_X64", nullptr, 0)) && StartAgain(L"root")) return 0;

    // Only one of them repairs: another start meanwhile shows that window, then waits for its end.
    HANDLE one = CreateMutexW(nullptr, FALSE, second ? L"Local\\Wander.Starter.Test" : L"Local\\Wander.Starter");
    if (one && WaitForSingleObject(one, 0) == WAIT_TIMEOUT)
    {
        if (HWND w = FindWindowW(L"WanderStarter", nullptr)) { ShowWindow(w, SW_SHOWNORMAL); SetForegroundWindow(w); }
        WaitForSingleObject(one, INFINITE);
        ReleaseMutex(one);
        if (wcscmp(why, L"done") != 0) StartAgain(L"done");
        return 0;
    }
    SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
    ReadSettings();
    g_before = Listed();
    bool ready = Repair(wcscmp(why, L"done") == 0 ? ErrStill : 0, second);
    if (ready) StartAgain(L"done");
    if (one) { ReleaseMutex(one); CloseHandle(one); }
    return ready ? 0 : 1;
}
