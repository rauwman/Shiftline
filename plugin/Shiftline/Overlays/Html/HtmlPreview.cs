using System;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Shiftline.Plugin
{
    /// <summary>Where an HTML overlay page lives: an overlay window above the game, or a preview on a settings page.</summary>
    internal interface IHtmlSurface
    {
        /// <summary>The page has (re)loaded and can take messages (send its layout again here).</summary>
        event Action PageReady;

        /// <summary>Every message of the page (JSON text), on the UI thread.</summary>
        event Action<string> PageMessage;

        void Post(string json);
    }

    /// <summary>
    /// The HTML preview of the settings pages. There is only one (<see cref="Shared"/>): it waits loaded in a hidden spot of
    /// the plugin's settings (<see cref="HtmlPreviewParking"/>) and a page borrows it with <see cref="MoveTo"/>, so opening a
    /// page shows the preview at once instead of starting a browser first. It uses the composition control of WebView2, which
    /// is drawn into the WPF page, so it scrolls and clips like everything else on the page.
    /// </summary>
    internal sealed class HtmlPreview : Border, IHtmlSurface
    {
        private const string StartPage = "preview.html?preview=1";     // every overlay page in one (see web/preview.html)
        private static HtmlPreview _shared;
        private static Decorator _parking;
        private WebView2CompositionControl _view;
        private bool _started;
        private bool _ready;
        private readonly BrowserGuard _guard;
        private int _generation;

        private HtmlPreview()
        {
            _guard = new BrowserGuard("HTML preview", Dispatcher, Rebuild);
            _view = CreateView();
            Child = _view;

            // The control shows the page as a bitmap. Smooth scaling blurs it as soon as it sits half a pixel off the
            // screen grid, so keep it on whole pixels and draw the bitmap 1:1.
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            Loaded += (sender, args) => Start();
        }

        private static WebView2CompositionControl CreateView()
        {
            WebView2CompositionControl view = new WebView2CompositionControl { DefaultBackgroundColor = System.Drawing.Color.Transparent };
            System.Windows.Media.RenderOptions.SetBitmapScalingMode(view, System.Windows.Media.BitmapScalingMode.NearestNeighbor);
            return view;
        }

        public event Action PageReady;

        public event Action<string> PageMessage;

        /// <summary>The one preview (created on first use, call on the UI thread).</summary>
        public static HtmlPreview Shared
        {
            get
            {
                if (_shared == null)
                {
                    _shared = new HtmlPreview();
                }

                return _shared;
            }
        }

        /// <summary>The page has loaded and takes messages.</summary>
        public bool IsReady
        {
            get { return _ready && !_guard.IsDown; }
        }

        /// <summary>Sets the hidden spot where the preview waits; it is parked there right away.</summary>
        public static void SetParking(Decorator parking)
        {
            _parking = parking;
            if (HtmlHost.RuntimeVersion() != null && (_shared == null || _shared.Parent == null))
            {
                Shared.MoveTo(parking);
            }
        }

        /// <summary>Puts the preview into <paramref name="host"/>, taking it out of wherever it is now.</summary>
        public void MoveTo(Decorator host)
        {
            if (host == null || host.Child == this)
            {
                return;
            }

            Decorator old = Parent as Decorator;
            if (old != null)
            {
                old.Child = null;
            }

            host.Child = this;
        }

        /// <summary>Gives the preview back to the hidden spot, if <paramref name="host"/> still has it.</summary>
        public void Release(Decorator host)
        {
            if (host == null || host.Child != this)
            {
                return;
            }

            host.Child = null;
            if (_parking != null)
            {
                _parking.Child = this;
            }
        }

        public void Post(string json)
        {
            if (_guard.IsDown)
            {
                return;
            }

            try
            {
                // reading CoreWebView2 throws as well once the browser process has crashed
                CoreWebView2 core = _view.CoreWebView2;
                if (core == null)
                {
                    return;
                }

                core.PostWebMessageAsJson(json);
            }
            catch (InvalidOperationException)
            {
                _guard.Restart();   // the browser process crashed
            }
            catch (Exception)
            {
                // the browser is closing
            }
        }

        /// <summary>
        /// The browser of the preview is dead (it crashed once shortly after rFactor 2 started; see BrowserGuard): build a new
        /// control and a new browser, then load the page again; the pages get PageReady and send their layout.
        /// </summary>
        private void Rebuild()
        {
            WebView2CompositionControl old = _view;
            _ready = false;
            HtmlHost.Reset(_generation);
            _view = CreateView();
            Child = _view;
            _started = false;
            try
            {
                old.Dispose();
            }
            catch (Exception)
            {
                // already dead
            }

            Start();
        }

        private async void Start()
        {
            if (_started)
            {
                return;
            }

            _started = true;
            _generation = HtmlHost.Generation;
            WebView2CompositionControl loaded = _view;
            try
            {
                await HtmlHost.Load(loaded, StartPage, json =>
                {
                    Action<string> handler = PageMessage;
                    if (handler != null)
                    {
                        handler(json);
                    }
                });
                _guard.Watch(loaded.CoreWebView2, StartPage, () => ReferenceEquals(loaded, _view));
                loaded.CoreWebView2.NavigationCompleted += (sender, args) =>
                {
                    if (!args.IsSuccess)
                    {
                        return;             // the error page after the page's process ended; the guard loads ours again
                    }

                    if (_guard.HasRestarted)
                    {
                        PluginLog.Info("HTML preview: page loaded again.");
                    }

                    _ready = true;
                    Action ready = PageReady;
                    if (ready != null)
                    {
                        ready();
                    }
                };
            }
            catch (Exception ex)
            {
                if (!ReferenceEquals(loaded, _view))
                {
                    return;                 // a newer start is on its way
                }

                _started = false;           // try again the next time it is shown
                PluginLog.Info("HTML preview: " + ex.GetType().Name + ": " + ex.Message);
                if (!(ex is WebView2RuntimeNotFoundException))
                {
                    _guard.Restart();
                }
            }
        }
    }

    /// <summary>
    /// The hidden spot in the plugin's settings where the shared HTML preview waits loaded (see <see cref="HtmlPreview"/>).
    /// It takes no room and cannot be seen or clicked.
    /// </summary>
    internal sealed class HtmlPreviewParking : Border
    {
        public HtmlPreviewParking()
        {
            Visibility = Visibility.Hidden;
            IsHitTestVisible = false;
            HorizontalAlignment = HorizontalAlignment.Left;
            VerticalAlignment = VerticalAlignment.Top;
            Width = 900;
            Height = 400;
            Loaded += (sender, args) => HtmlPreview.SetParking(this);
        }
    }
}
