// ==WindhawkMod==
// @id              chilimusic-bloom
// @name            ChiliMusic Bloom
// @description     Expand the ChiliMusic button in the centered Windows 11 taskbar
// @version         1.0
// @author          ChiliMusic Bloom contributors
// @include         explorer.exe
// @architecture    x86-64
// @compilerOptions -lole32 -loleaut32 -lruntimeobject -lshlwapi
// ==/WindhawkMod==
// GPL-3.0-or-later. TaskListButton symbol and FrameworkElement projection
// based on m417z's taskbar-icon-size (Windhawk mods, GPL-3.0).
#include <windhawk_utils.h>
#undef GetCurrentTime
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.UI.Xaml.h>
#include <winrt/Windows.UI.Xaml.Automation.h>
#include <winrt/Windows.UI.Xaml.Media.h>
#include <winrt/Windows.UI.Xaml.Automation.Peers.h>
#include <shlwapi.h>
#include <atomic>
#include <vector>
#include <cmath>
#include <algorithm>
#include <string>

using namespace winrt::Windows::UI::Xaml;
using namespace std::chrono_literals;
using Element = FrameworkElement;
using Tree = Media::VisualTreeHelper;
constexpr UINT SLOT = WM_APP + 0x413;
static std::atomic_bool stopping = false;
static std::atomic_bool active = false;
static HWND shell, player;
static Element button{nullptr};
static DispatcherTimer timer{nullptr};
static winrt::event_token token;
static double width0, opacity0, progress;
static ULONGLONG last, entered, leftAt;
static bool changing;
static void (WINAPI *original)(void*);

static HWND FindPlayer() {
    HWND w = nullptr;
    while ((w = FindWindowExW(nullptr, w, nullptr, L"chilimusic"))) {
        if (IsWindowVisible(w) && GetPropW(w, L"ChiliMusic.Bloom.Width")) return w;
    }
    return nullptr;
}

static RECT RectOf(Element const& el) {
    RECT r{};
    GetWindowRect(shell, &r);
    auto p = el.TransformToVisual(nullptr).TransformPoint({0,0});
    double s = GetDpiForWindow(shell) / 96.;
    r.left += lround(p.X*s);
    r.top += lround(p.Y*s);
    r.right = r.left + lround(el.ActualWidth()*s);
    r.bottom = r.top + lround(el.ActualHeight()*s);
    return r;
}

static void Finish() noexcept {
    try { if (timer) { timer.Stop(); timer.Tick(token); } } catch (...) {}
    try {
        if (button) {
            button.MinWidth(width0);
            button.Opacity(opacity0);
        }
    } catch (...) {}
    PostMessageW(player, SLOT, 0, 0);
    button = nullptr;
    timer = nullptr;
    changing = false;
    active = false;
}

static void Frame() {
    if (changing) return;
    changing = true;
    const auto now = GetTickCount64();
    auto w = (INT_PTR)GetPropW(player, L"ChiliMusic.Bloom.Width");
    if (stopping || !IsWindow(shell) || !IsWindowVisible(player) || !button.XamlRoot() || w < 240 || w > 480) {
        Finish(); return;
    }
    RECT r = RectOf(button);
    POINT mouse{};
    GetCursorPos(&mouse);
    bool inside = PtInRect(&r,mouse);
    if (inside) leftAt = 0;
    else if (!leftAt) leftAt = now;
    bool collapse = leftAt && now-leftAt > 110;
    if ((!inside && progress == 0) || IsHungAppWindow(player)) { Finish(); return; }
    double dt = std::min(48.,double(now-last));
    last = now;
    if (now-entered < 145) { changing=false; return; }
    progress = std::clamp(progress + (collapse ? -dt/240. : dt/365.), 0., 1.);
    if (progress == 0) { Finish(); return; }
    double smooth = progress*progress*(3-2*progress);
    double goal = 42. + (w-42.)*smooth;
    double minimum=std::max(width0,goal);
    if (std::abs(button.MinWidth()-minimum) > .01) {
        button.MinWidth(minimum);
        button.Opacity(opacity0*std::max(0.,1.-smooth*5));
        button.UpdateLayout();
    }
    r = RectOf(button);
    const double scale = GetDpiForWindow(shell)/96.;
    RECT bar{};
    GetWindowRect(shell,&bar);
    if (r.left < bar.left || r.right > bar.right || r.bottom > bar.bottom+1 ||
        r.right-r.left < (goal-4)*scale) { Finish(); return; }
    // Never paint over adjacent buttons when the shell denies the extra width.
    auto parent = Tree::GetParent(button);
    if (!parent) { Finish(); return; }
    for (int i=0; i<Tree::GetChildrenCount(parent); ++i) {
        auto other = Tree::GetChild(parent,i).try_as<Element>();
        if (!other || other == button || other.Visibility()!=Visibility::Visible ||
            other.ActualWidth()<=1 || winrt::get_class_name(other)!=L"Taskbar.TaskListButton") continue;
        auto a=RectOf(other);
        if(a.left+a.right < r.left+r.right) r.left=std::max(r.left,a.right); else r.right=std::min(r.right,a.left);
    }
    if (smooth > .15 && r.right-r.left>32*scale) {
        int gap = std::max(1L,lround(2*scale));
        PostMessageW(player,SLOT,MAKELPARAM(r.left+gap,r.top+gap),
            MAKELPARAM(r.right-r.left-gap*2,r.bottom-r.top-gap*2));
    } else PostMessageW(player,SLOT,0,0);
    changing=false;
}

static std::atomic_bool watching=false;
static DispatcherTimer watch{nullptr};
static winrt::event_token watchToken;
static std::vector<winrt::weak_ref<Element>> candidates;
static DWORD watchedThread;

static void Poll() {
    if (stopping) {
        watch.Stop();
        watch.Tick(watchToken);
        candidates.clear();
        watch=nullptr;
        watching=false;
        return;
    }
    if (active) return;
    POINT p{}; RECT bounds{};
    GetCursorPos(&p);
    if (!GetWindowRect(shell,&bounds) || !PtInRect(&bounds,p)) return;
    HWND target=FindPlayer();
    if (!target) return;
    auto snapshot=candidates;
    for (auto const& weak:snapshot) {
        auto element=weak.get();
        if (!element || !element.XamlRoot() || element.ActualWidth()<1) continue;
        auto rect=RectOf(element);
        if (!PtInRect(&rect,p)) continue;
        auto name=Automation::AutomationProperties::GetName(element);
        auto id=Automation::AutomationProperties::GetAutomationId(element);
        if(auto peer=Automation::Peers::FrameworkElementAutomationPeer::FromElement(element)){
            name=peer.GetName(); id=peer.GetAutomationId();
        }
        if (_wcsnicmp(name.c_str(),L"chilimusic",10)!=0 && !StrStrIW(id.c_str(),L"chilimusic")) continue;
        if (active.exchange(true)) return; // Only one expanding button.
        player=target;
        width0=element.MinWidth(); opacity0=element.Opacity();
        button=element;
        progress=0; last=entered=GetTickCount64(); leftAt=0;
        timer=DispatcherTimer();
        timer.Interval(16ms);
        token=timer.Tick([](auto const&,auto const&) noexcept {
            try { Frame(); } catch (...) { Finish(); }
        });
        timer.Start();
        return;
    }
}

static void WINAPI Update(void* self) {
    original(self);
    if (stopping || active || (watching && GetCurrentThreadId()!=watchedThread)) return;
    try {
        Element el{nullptr};
        (reinterpret_cast<IUnknown*>(self)+3)->QueryInterface(winrt::guid_of<Element>(),winrt::put_abi(el));
        if (!el) return;
        if (!watching) {
            if (watching.exchange(true)) return;
            watchedThread=GetCurrentThreadId();
            shell=FindWindowW(L"Shell_TrayWnd",nullptr);
            watch=DispatcherTimer();
            watch.Interval(70ms);
            watchToken=watch.Tick([](auto const&,auto const&) noexcept {
                try { Poll(); } catch (...) { if(active) Finish(); }
            });
            watch.Start();
        }
        std::erase_if(candidates,[](auto const& e){return !e.get();});
        for (auto const& e:candidates) if (e.get()==el) return;
        candidates.emplace_back(winrt::make_weak(el));
    } catch (...) {}
}

BOOL Wh_ModInit() {
    auto module=GetModuleHandleW(L"Taskbar.View.dll");
    if (!module) module=GetModuleHandleW(L"ExplorerExtensions.dll");
    if (!module) return FALSE; Wh_SetIntValue(L"Ready", -1);
    WindhawkUtils::SYMBOL_HOOK hooks[] = {
        {{L"private: void __cdecl winrt::Taskbar::implementation::TaskListButton::UpdateVisualStates(void)"},
         &original, Update}
    };
    bool ok=WindhawkUtils::HookSymbols(module,hooks,ARRAYSIZE(hooks)); Wh_SetIntValue(L"Ready", ok ? 6 : 0); return ok;
}

void Wh_ModBeforeUninit() {
    stopping=true;
    while (active || watching) Sleep(20);
}
