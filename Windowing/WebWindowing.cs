// Window management for Avalonia in a web page. Avalonia's browser backend supports a single view, but KillerPDF uses multiple windows.
// Each window, dialog and popup is an Avalonia top level with its own canvas, positioned on the page.
using System.Runtime.InteropServices.JavaScript;
using Avalonia;
using Avalonia.Browser;
using Avalonia.Browser.Interop;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Input.TextInput;
using Avalonia.Platform;
using Avalonia.Platform.Surfaces;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;

namespace KillerPDF.Web.Windowing;

/// <summary>Creates windows. All other platform services are provided by Avalonia's browser backend.</summary>
public sealed class WebWindowingPlatform : IWindowingPlatform
{
    internal static readonly List<WebWindowImpl> Open = [];
    public static void Register()
    {
        AvaloniaLocator.CurrentMutable
            .Bind<IWindowingPlatform>().ToConstant(new WebWindowingPlatform())
            .Bind<IScreenImpl>().ToConstant(WebScreens.Instance);
        WebDesktop.Attach();
    }
    public IWindowImpl CreateWindow() => new WebWindowImpl(null);
    public ITopLevelImpl CreateEmbeddableTopLevel() => new WebWindowImpl(null);
    public IWindowImpl CreateEmbeddableWindow() => new WebWindowImpl(null);
    public ITrayIconImpl? CreateTrayIcon() => null;
    public void GetWindowsZOrder(ReadOnlySpan<IWindowImpl> windows, Span<long> zOrder)
    {
        for (int i = 0; i < windows.Length; i++) zOrder[i] = ((WebWindowImpl)windows[i]).ZOrder;
    }
}

/// <summary>Presents the page as a single screen with the size of the browser tab.</summary>
internal sealed class WebScreens : IScreenImpl
{
    internal static readonly WebScreens Instance = new();
    private sealed class PageScreen() : PlatformScreen(new PlatformHandle(1, "PAGE"))
    {
        internal PageScreen Now()
        {
            Scaling = WebDesktop.Scaling;
            Bounds = WorkingArea = new(PixelPoint.Origin, WebDesktop.PixelSize);
            IsPrimary = true; DisplayName = "Browser";
            CurrentOrientation = Bounds.Width >= Bounds.Height ? ScreenOrientation.Landscape : ScreenOrientation.Portrait;
            return this;
        }
    }
    private readonly PageScreen _page = new();
    public int ScreenCount => 1;
    public IReadOnlyList<Screen> AllScreens => [_page.Now()];
    public Action? Changed { get; set; }
    public Screen? ScreenFromWindow(IWindowBaseImpl window) => _page.Now();
    public Screen? ScreenFromTopLevel(ITopLevelImpl topLevel) => _page.Now();
    public Screen? ScreenFromPoint(PixelPoint point) => _page.Now();
    public Screen? ScreenFromRect(PixelRect rect) => _page.Now();
    public Task<bool> RequestScreenDetails() => Task.FromResult(true);
}

/// <summary>The page: its size, and window events reported by the page script.</summary>
public static partial class WebDesktop
{
    public const string Module = "killer";
    /// <summary>The size of the page in CSS pixels.</summary>
    public static Size Size { get; private set; } = new(1280, 800);
    public static double Scaling { get; private set; } = 1;
    internal static PixelSize PixelSize => new((int)Math.Round(Size.Width * Scaling), (int)Math.Round(Size.Height * Scaling));
    internal static JSObject Global => BrowserWindowingPlatform.GlobalThis;

    internal static void Attach()
    {
        double[] size = PageSize(Global);
        (Size, Scaling) = (new(size[0], size[1]), size[2]);
    }

    /// <summary>Returns the window with the given ID, for drag-and-drop from outside the page.</summary>
    public static object? InputOf(int window) => WebWindowImpl.Find(window);
    public static void Drag(object window, RawDragEventType step, Point at, IDataTransfer data)
    {
        if (window is not WebWindowImpl { Root: { } root } to || AvaloniaLocator.Current.GetService<IDragDropDevice>() is not { } device) return;
        to.Input?.Invoke(new RawDragEvent(device, step, root, at, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link, RawInputModifiers.None));
    }

    [JSImport("windows.pageSize", Module)] private static partial double[] PageSize(JSObject global);
    [JSImport("windows.create", Module)] internal static partial JSObject Create(JSObject global, int id);
    [JSImport("windows.place", Module)] internal static partial void Place(JSObject host, double x, double y, double width, double height);
    [JSImport("windows.show", Module)] internal static partial void Show(JSObject host, int z, string kind);
    [JSImport("windows.reveal", Module)] internal static partial void Reveal(JSObject global);
    [JSImport("windows.hide", Module)] internal static partial void Hide(JSObject host);
    [JSImport("windows.raise", Module)] internal static partial void Raise(JSObject host, int z);
    [JSImport("windows.title", Module)] internal static partial void Title(JSObject host, string title);
    [JSImport("windows.hit", Module)] internal static partial void Hit(JSObject host, bool on);
    [JSImport("windows.drag", Module)] internal static partial void Drag(JSObject host, string edge, double minWidth, double minHeight, double maxWidth, double maxHeight);
    [JSImport("windows.minimize", Module)] internal static partial void Minimize(JSObject host, string title);
    [JSImport("windows.fullScreen", Module)] internal static partial void FullScreen(JSObject global, bool on);

    /// <summary>Called when the page is resized or zoomed.</summary>
    [JSExport] public static Task OnPageSize(double width, double height, double scaling)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (Size == new Size(width, height) && Scaling == scaling) return;
            (Size, Scaling) = (new(width, height), scaling);
            WebScreens.Instance.Changed?.Invoke();
            foreach (var window in WebWindowingPlatform.Open.ToArray()) window.PageChanged();
        }, DispatcherPriority.Input);
        return Task.CompletedTask;
    }

    /// <summary>Receives input-method text during and after composition. Avalonia's own handlers run on the page's main thread instead of
    /// the app's thread.</summary>
    [JSExport] internal static Task OnCompose(int window, string stage, string? text, double time)
    {
        Dispatcher.UIThread.Post(() => WebWindowImpl.Find(window)?.Compose(stage, text, (ulong)time), DispatcherPriority.Input);
        return Task.CompletedTask;
    }

    /// <summary>Called when the page script has moved or resized a window.</summary>
    [JSExport] public static Task OnPlaced(int id, double x, double y, double width, double height, bool done)
    {
        Dispatcher.UIThread.Post(() => WebWindowImpl.Find(id)?.PlacedByPage(new(x, y), new(width, height), done), DispatcherPriority.Input);
        return Task.CompletedTask;
    }

    /// <summary>Called when the mouse pointer leaves a window, to clear its pointer-over state.</summary>
    [JSExport] public static Task OnLeave(int id, int pointer)
    {
        Dispatcher.UIThread.Post(() => WebWindowImpl.Find(id)?.Leave(pointer), DispatcherPriority.Input);
        return Task.CompletedTask;
    }

    /// <summary>Called when the button of a minimized window is clicked.</summary>
    [JSExport] public static Task OnRestore(int id)
    {
        Dispatcher.UIThread.Post(() => WebWindowImpl.Find(id)?.Restore(), DispatcherPriority.Input);
        return Task.CompletedTask;
    }

    /// <summary>Called when the browser exits full screen without a request from the app, for example after Escape.</summary>
    [JSExport] public static Task OnLeftFullScreen()
    {
        Dispatcher.UIThread.Post(() => { foreach (var window in WebWindowingPlatform.Open.ToArray()) window.LeftFullScreen(); }, DispatcherPriority.Input);
        return Task.CompletedTask;
    }
}

/// <summary>A canvas that hosts an Avalonia browser top level. Panes are reused, because the render thread never releases a canvas and a
/// page can hold only a limited number of GPU contexts.</summary>
internal sealed class Pane
{
    private static readonly Dictionary<bool, Stack<Pane>> Spare = new() { [true] = new(), [false] = new() };
    private static int _last;
    internal int Id { get; } = ++_last;
    internal JSObject Host { get; }
    internal JSObject TextInput { get; }
    internal BrowserTopLevelImpl Top { get; }
    private readonly bool _gpu;

    private Pane(bool gpu)
    {
        _gpu = gpu;
        Host = WebDesktop.Create(WebDesktop.Global, Id);
        var parts = DomHelper.CreateAvaloniaHost(Host);
        TextInput = parts.GetPropertyAsJSObject("inputElement")!;
        // Only document windows use GPU rendering. Browsers allow about 16 GPU contexts per page, and the app can have more popups than
        // that.
        var chosen = AvaloniaLocator.Current.GetService<BrowserPlatformOptions>() ?? new();
        AvaloniaLocator.CurrentMutable.Bind<BrowserPlatformOptions>().ToConstant(gpu ? chosen : chosen with { RenderingMode = [BrowserRenderingMode.Software2D] });
        try { Top = new BrowserTopLevelImpl(Host, parts.GetPropertyAsJSObject("nativeHost")!, TextInput); }
        finally { AvaloniaLocator.CurrentMutable.Bind<BrowserPlatformOptions>().ToConstant(chosen); }
    }

    internal static Pane Take(bool gpu) => Spare[gpu].TryPop(out var spare) ? spare : new(gpu);
    internal void Return()
    {
        WebDesktop.Hide(Host);
        (Top.Input, Top.Paint, Top.Resized, Top.ScalingChanged, Top.Closed, Top.LostFocus, Top.TransparencyLevelChanged) = (null, null, null, null, null, null, null);
        Top.SetCursor(null);
        Spare[_gpu].Push(this);
    }
}

/// <summary>A window, dialog or popup.</summary>
internal sealed class WebWindowImpl : IWindowImpl, IPopupImpl
{
    private static readonly Dictionary<int, WebWindowImpl> ById = [];
    private static WebWindowImpl? _active;
    private static int _top = 10;
    private static int _gpuWindows;

    private readonly WebWindowImpl? _popupOf;
    private readonly ManagedPopupPositioner? _positioner;
    private readonly bool _gpu;
    private Pane? _pane;
    private WebWindowImpl? _owner;
    private bool _enabled = true, _shown, _topmost, _dragging, _minimized;
    private Point _at;   // in CSS pixels
    private Size _size = new(800, 600), _min, _max = Size.Infinity;
    private double _scaling = WebDesktop.Scaling;
    private WindowState _state;
    private Rect _normal;
    private string _title = "";
    private Action<RawInputEventArgs>? _input;

    internal static WebWindowImpl? Find(int id) => ById.GetValueOrDefault(id);
    internal int ZOrder { get; private set; }
    private bool IsPopup => _popupOf != null;

    internal WebWindowImpl(WebWindowImpl? popupOf)
    {
        _popupOf = popupOf;
        _gpu = popupOf == null && _gpuWindows < 6 && WebWindowingPlatform.Open.All(w => !w._shown || w.IsPopup);
        if (_gpu) _gpuWindows++;
        _pane = Pane.Take(_gpu);
        ById[_pane.Id] = this;
        _pane.Top.Input = OnInput;
        if (popupOf != null) _positioner = new(new ManagedPopupPositionerPopupImplHelper(popupOf, (at, size, _) => { MoveTo(at.ToPoint(_scaling)); SetSize(size, WindowResizeReason.Unspecified); }));
        else
        {
            // Windows without an explicit position are offset from the previous one, as on a desktop.
            _size = new(Math.Min(1280, WebDesktop.Size.Width * 0.85), Math.Min(900, WebDesktop.Size.Height * 0.85));
            int at = WebWindowingPlatform.Open.Count(w => !w.IsPopup) % 8 * 28;
            _at = new(at + 24, at + 24);
        }
        SyncSurface();
        WebWindowingPlatform.Open.Add(this);
    }

    private BrowserTopLevelImpl Top => _pane?.Top ?? throw new ObjectDisposedException(nameof(WebWindowImpl));

    // ---- Provided by Avalonia's browser top level ----
    public Compositor Compositor => Top.Compositor;
    public IPlatformRenderSurface[] Surfaces => _pane?.Top.Surfaces ?? [];
    public IPlatformHandle? Handle => _pane?.Top.Handle;
    public Action<RawInputEventArgs>? Input { get => _input; set => _input = value; }
    public Action<ITopLevelImpl.PaintOptions?>? Paint { get => _pane?.Top.Paint; set { if (_pane != null) Top.Paint = value; } }
    public Action<Size, WindowResizeReason>? Resized { get; set; }
    public Action<double>? ScalingChanged { get; set; }
    public Action<WindowTransparencyLevel>? TransparencyLevelChanged { get; set; }
    public Action? Closed { get; set; }
    public Action? LostFocus { get; set; }
    public AcrylicPlatformCompensationLevels AcrylicCompensationLevels { get; } = new(1, 1, 1);
    internal IInputRoot? Root { get; private set; }
    public void SetInputRoot(IInputRoot root) { Root = root; Top.SetInputRoot(root); }
    public void SetCursor(ICursorImpl? cursor) => _pane?.Top.SetCursor(cursor);
    public void SetFrameThemeVariant(PlatformThemeVariant? variant) { }
    public object? TryGetFeature(Type feature) => feature == typeof(IScreenImpl) ? WebScreens.Instance : feature == typeof(ITextInputMethodImpl) ? _typing ??= new(this) : _pane?.Top.TryGetFeature(feature);

    /// <summary>Text input through the browser top level's input method. That implementation moves the focus to its own window when a text
    /// box loses focus, even if another window has become active, so the active window takes the focus back.</summary>
    private sealed class Typing(WebWindowImpl window) : ITextInputMethodImpl
    {
        private ITextInputMethodImpl? Page => window._pane?.Top.TryGetFeature(typeof(ITextInputMethodImpl)) as ITextInputMethodImpl;
        internal bool Wanted { get; private set; }
        public void SetClient(TextInputMethodClient? client)
        {
            Wanted = client != null;
            Page?.SetClient(client);
            if (client == null && _active != window) _active?.TakeFocus();
        }
        public void SetCursorRect(Rect rect) { if (Wanted) Page?.SetCursorRect(rect); }
        public void SetOptions(TextInputOptions options) => Page?.SetOptions(options);
        public void Reset() => Page?.Reset();
    }
    private Typing? _typing;
    internal void Compose(string stage, string? text, ulong time)
    {
        if (_pane?.Top.InputHandler.TextInputMethod is not { } typing) return;
        if (stage == "compositionstart") typing.OnCompositionStart();
        else if (stage == "compositionupdate") typing.OnCompositionUpdate(text);
        else typing.OnCompositionEnd(time, text);
    }
    public IPopupImpl? CreatePopup() => new WebWindowImpl(this);

    // The canvas is transparent wherever nothing is drawn, so both levels are always supported.
    public WindowTransparencyLevel TransparencyLevel { get; private set; } = WindowTransparencyLevel.Transparent;
    public void SetTransparencyLevelHint(IReadOnlyList<WindowTransparencyLevel> wanted)
    {
        var level = wanted.FirstOrDefault(l => l == WindowTransparencyLevel.Transparent || l == WindowTransparencyLevel.None);
        if (wanted.Count == 0) level = WindowTransparencyLevel.None;
        if (level == TransparencyLevel) return;
        TransparencyLevel = level;
        TransparencyLevelChanged?.Invoke(level);
    }

    // ---- Size and position ----
    public double RenderScaling => _scaling;
    public double DesktopScaling => _scaling;
    public Size ClientSize => _size;
    public Size? FrameSize => null;
    public Size MaxAutoSizeHint => WebDesktop.Size;
    public PixelPoint Position => PixelPoint.FromPoint(_at, _scaling);
    public Action<PixelPoint>? PositionChanged { get; set; }
    public Point PointToClient(PixelPoint point) => (point - Position).ToPoint(_scaling);
    public PixelPoint PointToScreen(Point point) => PixelPoint.FromPoint(point, _scaling) + Position;
    public IPopupPositioner? PopupPositioner => _positioner;

    /// <summary>Updates the render surface to the actual canvas size immediately, so that no frame is drawn at the previous size.</summary>
    private void SyncSurface() =>
        Top.Surface?.OnSizeChanged(Math.Max(1, Math.Round(_size.Width * _scaling)), Math.Max(1, Math.Round(_size.Height * _scaling)), _scaling);

    private void PlaceOnPage() { if (_pane != null) WebDesktop.Place(_pane.Host, _at.X, _at.Y, _size.Width, _size.Height); }

    private void MoveTo(Point at)
    {
        if (at == _at) return;
        _at = at;
        PlaceOnPage();
        PositionChanged?.Invoke(Position);
    }

    private void SetSize(Size size, WindowResizeReason reason)
    {
        // Round to whole device pixels to avoid scaling the canvas.
        size = new(Math.Max(1, Math.Round(size.Width * _scaling)) / _scaling, Math.Max(1, Math.Round(size.Height * _scaling)) / _scaling);
        if (size == _size) return;
        _size = size;
        SyncSurface();
        PlaceOnPage();
        Resized?.Invoke(size, reason);
    }

    public void Move(PixelPoint point) { if (_state is WindowState.Normal) MoveTo(point.ToPoint(_scaling)); else _normal = _normal.WithX(point.X / _scaling).WithY(point.Y / _scaling); }
    public void Resize(Size size, WindowResizeReason reason)
    {
        if (_state is not WindowState.Normal && !IsPopup) { if (reason != WindowResizeReason.Layout) _normal = _normal.WithWidth(size.Width).WithHeight(size.Height); return; }
        SetSize(size, reason);
    }
    public void SetMinMaxSize(Size min, Size max) => (_min, _max) = (min, max);

    internal void PageChanged()
    {
        if (_pane == null) return;
        if (_scaling != WebDesktop.Scaling)
        {
            _scaling = WebDesktop.Scaling;
            SyncSurface();
            ScalingChanged?.Invoke(_scaling);
        }
        if (IsPopup) return;
        if (_state is WindowState.Maximized or WindowState.FullScreen) Fill();
        else
        {
            // Keep the title bar within reach.
            var room = WebDesktop.Size;
            MoveTo(new(Math.Clamp(_at.X, Math.Min(0, 80 - _size.Width), Math.Max(0, room.Width - 80)), Math.Clamp(_at.Y, 0, Math.Max(0, room.Height - 40))));
        }
    }

    private void Fill() { MoveTo(default); SetSize(WebDesktop.Size, WindowResizeReason.User); }

    // ---- Interactive move and resize. The page script tracks the pointer to avoid lag. ----
    public void BeginMoveDrag(PointerPressedEventArgs e) => StartDrag("move", e);
    public void BeginResizeDrag(WindowEdge edge, PointerPressedEventArgs e) => StartDrag(edge switch
    {
        WindowEdge.North => "n", WindowEdge.South => "s", WindowEdge.East => "e", WindowEdge.West => "w",
        WindowEdge.NorthEast => "ne", WindowEdge.NorthWest => "nw", WindowEdge.SouthEast => "se", _ => "sw",
    }, e);
    private void StartDrag(string edge, PointerPressedEventArgs e)
    {
        if (_pane == null || _state is WindowState.FullScreen || edge != "move" && _state != WindowState.Normal) return;
        if (_state == WindowState.Maximized)
        {
            // Dragging a maximized window by its title bar restores its normal size under the pointer.
            var pointer = e.GetPosition(null);
            double share = pointer.X / Math.Max(1, _size.Width);
            WindowState = WindowState.Normal;
            WindowStateChanged?.Invoke(_state);
            MoveTo(new(pointer.X - _size.Width * share, 0));
        }
        e.Pointer.Capture(null);
        _dragging = true;
        WebDesktop.Drag(_pane.Host, edge, Math.Max(_min.Width, 80), Math.Max(_min.Height, 40), double.IsFinite(_max.Width) ? _max.Width : 1e6, double.IsFinite(_max.Height) ? _max.Height : 1e6);
    }
    internal void PlacedByPage(Point at, Size size, bool done)
    {
        if (_pane == null) return;
        if (at != _at) { _at = at; PositionChanged?.Invoke(Position); }
        if (size != _size) SetSize(size, WindowResizeReason.User);
        if (done) _dragging = false;
    }

    internal void Leave(int pointer)
    {
        if (_pane == null || Root is not { } root) return;
        var device = (IMouseDevice)Top.InputHandler.GetPointerDevice(BrowserInputLayout.PointerType.Mouse, pointer);
        _input?.Invoke(new RawPointerEventArgs(device, (ulong)Environment.TickCount64, root, RawPointerEventType.LeaveWindow, new Point(-1, -1), RawInputModifiers.None));
    }

    // ---- Showing, stacking order and focus ----
    public void Show(bool activate, bool isDialog)
    {
        if (_pane == null) return;
        _shown = true; _minimized = false;
        PlaceOnPage();
        WebDesktop.Show(_pane.Host, ZOrder = ++_top, IsPopup ? "popup" : "window");
        if (IsPopup) return;
        if (!_revealed) { _revealed = true; _ = Reveal(); }
        // Additional document windows open at desktop size. The app sets that size while opening, so it is checked again afterwards.
        if (!isDialog) { FitPage(); Dispatcher.UIThread.Post(FitPage, DispatcherPriority.Loaded); }
        KeepOrder();
        // The app assigns the normal size while opening. A window that fills the page must report its actual size afterwards.
        if (_state != WindowState.Normal) Dispatcher.UIThread.Post(() => { if (_pane != null) Resized?.Invoke(_size, WindowResizeReason.User); }, DispatcherPriority.Send);
        if (activate) Activate();
    }
    private void FitPage()
    {
        if (_pane == null || !_shown || _state != WindowState.Normal) return;
        var room = WebDesktop.Size;
        SetSize(new(Math.Min(_size.Width, Math.Max(_min.Width, room.Width * 0.9)), Math.Min(_size.Height, Math.Max(_min.Height, room.Height * 0.9))), WindowResizeReason.User);
        MoveTo(new(Math.Clamp(_at.X, 0, Math.Max(0, room.Width - _size.Width)), Math.Clamp(_at.Y, 0, Math.Max(0, room.Height - _size.Height))));
    }
    private static bool _revealed;
    /// <summary>Keeps the splash screen visible until the first window has rendered.</summary>
    private async Task Reveal()
    {
        await Compositor.RequestCompositionBatchCommitAsync().Rendered;
        WebDesktop.Reveal(WebDesktop.Global);
    }
    public void Hide()
    {
        if (_pane == null) return;
        _shown = false;
        WebDesktop.Hide(_pane.Host);
        if (IsPopup) _active?.TakeFocus();   // focus in a popup's text box ends when the popup closes
        GiveUpFocus();
    }
    public void Activate()
    {
        if (_pane == null || IsPopup || !_shown) return;
        if (_minimized) { Restore(); return; }
        Raise();
        if (_active != this)
        {
            var before = _active;
            _active = this;
            Dispatcher.UIThread.Post(() =>
            {
                before?.Deactivated?.Invoke();
                if (_active == this && _pane != null) Activated?.Invoke();
            }, DispatcherPriority.Input);
        }
        WebDesktop.Title(_pane.Host, _title);
        TakeFocus();
    }
    public void TakeFocus()
    {
        if (_pane == null) return;
        if (_typing is { Wanted: true }) InputHelper.FocusElement(_pane.TextInput); else InputHelper.FocusHost(_pane.Host, _pane.TextInput);
    }
    public Action? Activated { get; set; }
    public Action? Deactivated { get; set; }

    private void Raise()
    {
        if (_pane == null || ZOrder == _top) return;
        WebDesktop.Raise(_pane.Host, ZOrder = ++_top);
        KeepOrder();
    }
    /// <summary>Keeps owned windows above their owner: dialogs first, then popups.</summary>
    private void KeepOrder()
    {
        foreach (var over in WebWindowingPlatform.Open.Where(w => w._shown && w != this && (w._owner == this || w._popupOf == this || w._topmost && !_topmost)).OrderBy(w => w._popupOf != null).ThenBy(w => w.ZOrder).ToArray())
        {
            if (over._pane == null) continue;
            WebDesktop.Raise(over._pane.Host, over.ZOrder = ++_top);
            over.KeepOrder();
        }
    }
    private void GiveUpFocus()
    {
        if (_active != this) return;
        _active = null;
        Deactivated?.Invoke();
        var next = _owner is { _shown: true } own ? own : WebWindowingPlatform.Open.Where(w => w._shown && !w.IsPopup && !w._minimized && w != this).MaxBy(w => w.ZOrder);
        next?.Activate();
    }

    public void SetTopmost(bool value) { _topmost = value; if (value) Raise(); }
    public void SetParent(IWindowImpl? parent) => _owner = parent as WebWindowImpl;
    public void SetEnabled(bool enable) => _enabled = enable;
    public Action? GotInputWhenDisabled { get; set; }
    public void SetHitTestVisible(bool on) { if (_pane != null) WebDesktop.Hit(_pane.Host, on); }
    public void SetWindowManagerAddShadowHint(bool enabled) { }

    private void OnInput(RawInputEventArgs e)
    {
        bool press = e is RawPointerEventArgs { Type: RawPointerEventType.LeftButtonDown or RawPointerEventType.RightButtonDown or RawPointerEventType.MiddleButtonDown or RawPointerEventType.TouchBegin };
        if (!_enabled)
        {
            e.Handled = true;
            if (press) GotInputWhenDisabled?.Invoke();
            // Send keys to the topmost dialog. While a dialog is opening, the page can still deliver them to the window below it.
            if (e is RawKeyEventArgs or RawTextInputEventArgs) WebWindowingPlatform.Open.Where(w => w._shown && w._enabled && !w.IsPopup).MaxBy(w => w.ZOrder)?.Activate();
            return;
        }
        if (_dragging && e is RawPointerEventArgs { Type: RawPointerEventType.Move }) return;
        if (press && !IsPopup) { if (_active != this) Activate(); else TakeFocus(); }
        _input?.Invoke(e);
    }

    // ---- Window state ----
    public bool WindowStateGetterIsUsable => true;
    public Action<WindowState>? WindowStateChanged { get; set; }
    public WindowState WindowState
    {
        get => _minimized ? WindowState.Minimized : _state;
        set
        {
            if (_pane == null) return;
            if (value == WindowState.Minimized)
            {
                if (_minimized) return;
                _minimized = true;
                if (_shown) WebDesktop.Minimize(_pane.Host, _title);
                GiveUpFocus();
                return;
            }
            bool back = _minimized;
            _minimized = false;
            if (back && _shown) WebDesktop.Show(_pane.Host, ZOrder = ++_top, "window");
            if (value == _state) return;
            var was = _state;
            if (was == WindowState.Normal) _normal = new(_at, _size);
            _state = value;
            if (was == WindowState.FullScreen) WebDesktop.FullScreen(WebDesktop.Global, false);
            if (value == WindowState.FullScreen) WebDesktop.FullScreen(WebDesktop.Global, true);
            if (value == WindowState.Normal) Unfill();
            else Fill();
        }
    }
    /// <summary>Restores the normal size, limited to the page so that the window edges remain reachable.</summary>
    private void Unfill()
    {
        var room = WebDesktop.Size;
        Size size = new(Math.Min(_normal.Width, Math.Max(_min.Width, room.Width * 0.9)), Math.Min(_normal.Height, Math.Max(_min.Height, room.Height * 0.9)));
        MoveTo(size == _normal.Size ? _normal.Position : new(Math.Max(0, Math.Round((room.Width - size.Width) / 2)), Math.Max(0, Math.Round((room.Height - size.Height) / 2))));
        SetSize(size, WindowResizeReason.User);
    }
    internal void Restore() { WindowState = _state; WindowStateChanged?.Invoke(_state); Activate(); }
    internal void LeftFullScreen()
    {
        if (_state != WindowState.FullScreen) return;
        WindowState = WindowState.Maximized;
        WindowStateChanged?.Invoke(_state);
    }

    // ---- Other window manager functions ----
    public void SetTitle(string? title) { _title = title ?? ""; if (_active == this && _pane != null) WebDesktop.Title(_pane.Host, _title); }
    public void SetIcon(IWindowIconImpl? icon) { }
    public void ShowTaskbarIcon(bool value) { }
    public void CanResize(bool value) { }
    public void SetCanMinimize(bool value) { }
    public void SetCanMaximize(bool value) { }
    public void SetWindowDecorations(WindowDecorations enabled) { }
    public Func<WindowCloseReason, bool>? Closing { get; set; }
    public bool IsClientAreaExtendedToDecorations => false;
    public Action<bool>? ExtendClientAreaToDecorationsChanged { get; set; }
    public bool NeedsManagedDecorations => false;
    public PlatformRequestedDrawnDecoration RequestedDrawnDecorations => PlatformRequestedDrawnDecoration.None;
    public Thickness ExtendedMargins => default;
    public Thickness OffScreenMargin => default;
    public void SetExtendClientAreaToDecorationsHint(bool extend) { }
    public void SetExtendClientAreaTitleBarHeightHint(double height) { }

    public void Dispose()
    {
        if (_pane is not { } pane) return;
        _shown = false;
        WebWindowingPlatform.Open.Remove(this);
        ById.Remove(pane.Id);
        if (_state == WindowState.FullScreen) WebDesktop.FullScreen(WebDesktop.Global, false);
        WebDesktop.Hide(pane.Host);
        if (IsPopup) _active?.TakeFocus();
        GiveUpFocus();
        Closed?.Invoke();
        if (_gpu) _gpuWindows--;
        _pane = null;
        pane.Return();
    }
}
