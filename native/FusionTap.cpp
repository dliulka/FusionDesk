// FusionTap.dll — FusionDesk's own taskbar engine for Windows 11.
//
// The Windows 11 taskbar is drawn with XAML inside explorer.exe, so SetWindowCompositionAttribute alone
// cannot make it transparent: the XAML rectangles "BackgroundFill"/"BackgroundStroke" paint over it.
// FusionDesk calls InjectTap(pid) → InitializeXamlDiagnosticsEx loads this DLL into explorer as a
// XAML diagnostics "TAP". The TAP watches the visual tree, finds those rectangles under
// Taskbar.TaskbarBackground and sets their Opacity to 0 (or back to 1).
// The on/off switch is HKCU\Software\FusionDesk : TaskbarXaml (DWORD, 1 = hide XAML background).

#include <unknwn.h>
#include <windows.h>
#include <ocidl.h>
#include <xamlOM.h>
#undef GetCurrentTime

#include <winrt/base.h>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.UI.Core.h>
#include <winrt/Windows.UI.Xaml.h>
#include <winrt/Windows.UI.Xaml.Shapes.h>

#include <map>
#include <mutex>
#include <string>
#include <thread>
#include <tuple>
#include <vector>

namespace wux = winrt::Windows::UI::Xaml;

// {6E3B1C52-9A4D-4F1E-B7C2-5D8A0F3E9B71}
static const CLSID CLSID_FusionTap = { 0x6e3b1c52, 0x9a4d, 0x4f1e, { 0xb7, 0xc2, 0x5d, 0x8a, 0x0f, 0x3e, 0x9b, 0x71 } };

static HMODULE g_module;
static std::mutex g_lock;
static std::map<InstanceHandle, std::pair<std::wstring, InstanceHandle>> g_tree; // handle -> (type, parent)
static std::vector<winrt::weak_ref<wux::Shapes::Shape>> g_shapes;
static volatile bool g_hide = false;
static volatile bool g_started = false;

static const wchar_t* kKey = L"Software\\FusionDesk";

static void TapLog(const char* msg)
{
    wchar_t path[MAX_PATH];
    DWORD n = GetEnvironmentVariableW(L"APPDATA", path, MAX_PATH);
    if (!n) return;
    wcscat_s(path, L"\\FusionDesk\\tap.log");
    HANDLE h = CreateFileW(path, FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_ALWAYS, 0, nullptr);
    if (h == INVALID_HANDLE_VALUE) return;
    SetFilePointer(h, 0, nullptr, FILE_END);
    SYSTEMTIME t; GetLocalTime(&t);
    char line[512];
    int len = wsprintfA(line, "%02d:%02d:%02d [tap pid=%lu] %s\r\n", t.wHour, t.wMinute, t.wSecond, GetCurrentProcessId(), msg);
    DWORD w; WriteFile(h, line, len, &w, nullptr);
    CloseHandle(h);
}

static bool ReadHide()
{
    DWORD v = 0, sz = sizeof(v);
    if (RegGetValueW(HKEY_CURRENT_USER, kKey, L"TaskbarXaml", RRF_RT_REG_DWORD, nullptr, &v, &sz) != ERROR_SUCCESS) return false;
    return v != 0;
}

static void ApplyTo(wux::Shapes::Shape const& shape, bool hide)
{
    try
    {
        auto d = shape.Dispatcher();
        d.RunAsync(winrt::Windows::UI::Core::CoreDispatcherPriority::Normal, [shape, hide]()
        {
            try { shape.Opacity(hide ? 0.0 : 1.0); } catch (...) {}
        });
    }
    catch (...) {}
}

static void ApplyAll()
{
    std::lock_guard<std::mutex> l(g_lock);
    bool hide = g_hide;
    for (auto it = g_shapes.begin(); it != g_shapes.end();)
    {
        auto s = it->get();
        if (!s) { it = g_shapes.erase(it); continue; }
        ApplyTo(s, hide);
        ++it;
    }
}

static void WatchRegistry()
{
    HKEY key = nullptr;
    RegCreateKeyExW(HKEY_CURRENT_USER, kKey, 0, nullptr, 0, KEY_READ | KEY_NOTIFY, nullptr, &key, nullptr);
    if (!key) return;
    HANDLE ev = CreateEventW(nullptr, FALSE, FALSE, nullptr);
    for (;;)
    {
        if (RegNotifyChangeKeyValue(key, FALSE, REG_NOTIFY_CHANGE_LAST_SET, ev, TRUE) != ERROR_SUCCESS) break;
        WaitForSingleObject(ev, INFINITE);
        bool h = ReadHide();
        if (h != g_hide) { g_hide = h; ApplyAll(); }
    }
}

// must be called with g_lock held
static bool UnderTaskbarBackground(InstanceHandle h)
{
    for (int depth = 0; depth < 8 && h != 0; depth++)
    {
        auto it = g_tree.find(h);
        if (it == g_tree.end()) return false;
        if (it->second.first == L"Taskbar.TaskbarBackground") return true;
        h = it->second.second;
    }
    return false;
}

struct Tap : winrt::implements<Tap, IObjectWithSite, IVisualTreeServiceCallback2>
{
    winrt::com_ptr<IUnknown> site;
    winrt::com_ptr<IXamlDiagnostics> diag;

    HRESULT STDMETHODCALLTYPE SetSite(IUnknown* s) noexcept override
    {
        site.copy_from(s);
        diag = nullptr;
        if (!s) return S_OK;
        diag = site.try_as<IXamlDiagnostics>();
        if (!diag) return E_FAIL;
        TapLog("SetSite");
        if (g_started) return S_OK; // one engine per explorer process
        g_started = true;
        g_hide = ReadHide();

        // AdviseVisualTreeChange must not run inside SetSite (it would deadlock).
        auto self = get_strong();
        std::thread([self]()
        {
            winrt::init_apartment(winrt::apartment_type::multi_threaded);
            auto vts = self->diag.try_as<IVisualTreeService3>();
            if (vts) vts->AdviseVisualTreeChange(self.get());
        }).detach();
        std::thread(WatchRegistry).detach();
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE GetSite(REFIID riid, void** ppv) noexcept override
    {
        if (!site) { *ppv = nullptr; return E_FAIL; }
        return site->QueryInterface(riid, ppv);
    }

    HRESULT STDMETHODCALLTYPE OnVisualTreeChange(ParentChildRelation rel, VisualElement el, VisualMutationType mt) noexcept override
    {
        try
        {
            std::lock_guard<std::mutex> l(g_lock);
            if (mt == Add)
            {
                std::wstring type = el.Type ? el.Type : L"";
                g_tree[el.Handle] = { type, rel.Parent };
                if (type == L"Windows.UI.Xaml.Shapes.Rectangle" && el.Name &&
                    (wcscmp(el.Name, L"BackgroundFill") == 0 || wcscmp(el.Name, L"BackgroundStroke") == 0) &&
                    UnderTaskbarBackground(rel.Parent))
                {
                    winrt::com_ptr<::IInspectable> insp;
                    if (diag && SUCCEEDED(diag->GetIInspectableFromHandle(el.Handle, insp.put())))
                    {
                        auto shape = insp.try_as<wux::Shapes::Shape>();
                        if (shape)
                        {
                            g_shapes.push_back(winrt::make_weak(shape));
                            { char b[128]; wsprintfA(b, "found %S (total=%d)", el.Name, (int)g_shapes.size()); TapLog(b); }
                            if (g_hide) ApplyTo(shape, true);
                        }
                    }
                }
            }
            else if (mt == Remove)
            {
                g_tree.erase(el.Handle);
            }
        }
        catch (...) {}
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE OnElementStateChanged(InstanceHandle, VisualElementState, LPCWSTR) noexcept override
    {
        return S_OK;
    }
};

struct Factory : winrt::implements<Factory, IClassFactory>
{
    HRESULT STDMETHODCALLTYPE CreateInstance(IUnknown* outer, REFIID riid, void** ppv) noexcept override
    {
        *ppv = nullptr;
        if (outer) return CLASS_E_NOAGGREGATION;
        try { return winrt::make<Tap>().as<IUnknown>()->QueryInterface(riid, ppv); }
        catch (...) { return winrt::to_hresult(); }
    }
    HRESULT STDMETHODCALLTYPE LockServer(BOOL) noexcept override { return S_OK; }
};

STDAPI DllGetClassObject(REFCLSID clsid, REFIID riid, void** ppv)
{
    *ppv = nullptr;
    if (clsid != CLSID_FusionTap) return CLASS_E_CLASSNOTAVAILABLE;
    try { return winrt::make<Factory>().as<IUnknown>()->QueryInterface(riid, ppv); }
    catch (...) { return winrt::to_hresult(); }
}

STDAPI DllCanUnloadNow() { return S_FALSE; } // stays loaded in explorer

typedef HRESULT(WINAPI* PFN_IXDE)(LPCWSTR, DWORD, LPCWSTR, LPCWSTR, CLSID, LPCWSTR);

// Runs on a thread inside explorer.exe. Initializes XAML diagnostics on THIS process, which loads this
// same DLL as a TAP (CLSID_FusionTap) and starts the visual-tree watcher. Must be in-process:
// InitializeXamlDiagnosticsEx called from another process returns ERROR_NOT_FOUND here.
static DWORD WINAPI Install(LPVOID)
{
    wchar_t path[MAX_PATH];
    if (!GetModuleFileNameW(g_module, path, MAX_PATH)) return 1;

    HMODULE xaml = LoadLibraryExW(L"Windows.UI.Xaml.dll", nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32);
    if (!xaml) return 2;
    auto ixde = reinterpret_cast<PFN_IXDE>(GetProcAddress(xaml, "InitializeXamlDiagnosticsEx"));
    if (!ixde) return 3;

    TapLog("Install start");
    DWORD pid = GetCurrentProcessId();
    HRESULT hr = E_FAIL;
    for (int attempt = 1; attempt <= 60 && FAILED(hr); attempt++)
    {
        // XAML diagnostics can be initialized only once per thread, so use a fresh endpoint each try.
        wchar_t ep[64];
        swprintf_s(ep, L"FusionDeskDiag%d", attempt);
        HRESULT local = E_FAIL;
        HANDLE t = CreateThread(nullptr, 0, [](LPVOID p) -> DWORD
        {
            auto a = reinterpret_cast<std::tuple<PFN_IXDE, const wchar_t*, DWORD, const wchar_t*, HRESULT*>*>(p);
            *std::get<4>(*a) = std::get<0>(*a)(std::get<1>(*a), std::get<2>(*a), nullptr, std::get<3>(*a), CLSID_FusionTap, nullptr);
            return 0;
        }, new std::tuple<PFN_IXDE, const wchar_t*, DWORD, const wchar_t*, HRESULT*>(ixde, ep, pid, path, &local), 0, nullptr);
        if (t) { WaitForSingleObject(t, INFINITE); CloseHandle(t); }
        hr = local;
        if (FAILED(hr)) Sleep(500);
    }
    { char b[64]; wsprintfA(b, "IXDE hr=0x%08lX", (unsigned long)hr); TapLog(b); }
    HANDLE ready = OpenEventW(EVENT_MODIFY_STATE, FALSE, L"FusionDeskTapReady");
    if (ready) { SetEvent(ready); CloseHandle(ready); }
    return SUCCEEDED(hr) ? 0 : (DWORD)hr;
}

// Exported hook procedure. Its only purpose: SetWindowsHookEx maps this DLL into explorer so DllMain runs.
extern "C" LRESULT CALLBACK CwpHook(int code, WPARAM wParam, LPARAM lParam)
{
    return CallNextHookEx(nullptr, code, wParam, lParam);
}

static bool InExplorer()
{
    wchar_t exe[MAX_PATH];
    if (!GetModuleFileNameW(nullptr, exe, MAX_PATH)) return false;
    const wchar_t* name = wcsrchr(exe, L'\\');
    name = name ? name + 1 : exe;
    return _wcsicmp(name, L"explorer.exe") == 0;
}

BOOL APIENTRY DllMain(HMODULE m, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH)
    {
        g_module = m;
        DisableThreadLibraryCalls(m);
        TapLog("DllMain attach");
        if (InExplorer())
        {
            HANDLE t = CreateThread(nullptr, 0, Install, nullptr, 0, nullptr);
            if (t) CloseHandle(t);
        }
    }
    return TRUE;
}
