using System;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace Shiftline.Plugin
{
    /// <summary>
    /// Watches the browser behind one page (an overlay window or the preview) and brings the page back when a process of
    /// WebView2 ends: the browser process (the control is dead, its owner builds a new one) or only the page's own process
    /// (the control lives, the page is loaded again). Restarts wait a little longer each time and stop after
    /// <see cref="Limit"/> in a row; a quiet <see cref="QuietMinutes"/> minutes start the count again. UI thread only.
    /// </summary>
    internal sealed class BrowserGuard
    {
        private const int QuietMinutes = 10;
        private static readonly int[] DelaySeconds = { 0, 2, 10, 30, 60 };
        private static string _lastFailure;
        private static DateTime _lastFailureTime;

        private readonly string _name;
        private readonly Action _rebuild;
        private readonly DispatcherTimer _timer;
        private Action _next;
        private int _count;
        private DateTime _last;
        private bool _stopped;
        private bool _gaveUp;

        /// <summary><paramref name="rebuild"/> replaces the dead control and starts the page in the new one.</summary>
        public BrowserGuard(string name, Dispatcher dispatcher, Action rebuild)
        {
            _name = name;
            _rebuild = rebuild;
            _timer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher);
            _timer.Tick += (sender, args) => RunNext();
        }

        private static int Limit
        {
            get { return DelaySeconds.Length; }
        }

        /// <summary>A restart is on its way, or there were too many: do not touch the control (a dead one throws on every use).</summary>
        public bool IsDown
        {
            get { return _next != null || _gaveUp || _stopped; }
        }

        /// <summary>The page was restarted at least once in this row.</summary>
        public bool HasRestarted
        {
            get { return _count > 0; }
        }

        /// <summary>Follows the processes of a control that has just started; <paramref name="page"/> is what it shows.</summary>
        public void Watch(CoreWebView2 core, string page, Func<bool> isCurrent)
        {
            core.ProcessFailed += (sender, args) =>
            {
                if (!isCurrent())
                {
                    return;
                }

                if (args.ProcessFailedKind != CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
                {
                    LogFailure(args);       // a busy page is reported again and again, and comes back by itself
                }

                if (args.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
                {
                    Restart();
                }
                else if (args.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited && _next == null)
                {
                    Schedule(() =>
                    {
                        if (isCurrent())
                        {
                            core.Navigate(HtmlHost.Origin + page);
                        }
                    });
                }
            };
        }

        /// <summary>The control is dead or did not start: have a new one built.</summary>
        public void Restart()
        {
            if (_next == _rebuild)
            {
                return;
            }

            Schedule(_rebuild);
        }

        /// <summary>The owner is closed: no more restarts.</summary>
        public void Stop()
        {
            _stopped = true;
            _timer.Stop();
            _next = null;
        }

        private void Schedule(Action action)
        {
            if (_stopped || _gaveUp)
            {
                return;
            }

            if (_next != null)
            {
                _next = action;             // the browser went as well while the page waited for its restart
                return;
            }

            DateTime now = DateTime.UtcNow;
            if (_count > 0 && (now - _last).TotalMinutes >= QuietMinutes)
            {
                _count = 0;
            }

            if (_count >= Limit)
            {
                _gaveUp = true;
                PluginLog.Info(_name + ": the browser stopped too often, not starting it again.");
                return;
            }

            int delay = DelaySeconds[_count];
            _count++;
            _last = now;
            _next = action;
            PluginLog.Info(_name + ": the browser stopped, starting it again (" + _count + (delay > 0 ? ", in " + delay + " s" : string.Empty) + ").");
            _timer.Interval = TimeSpan.FromSeconds(delay);
            _timer.Start();
        }

        private void RunNext()
        {
            _timer.Stop();
            Action action = _next;
            _next = null;                   // first: a start that fails at once asks for the next restart
            if (action == null)
            {
                return;
            }

            try
            {
                action();
            }
            catch (Exception ex)
            {
                PluginLog.Info(_name + ": could not restart the browser: " + ex.Message);
                Restart();
            }
        }

        /// <summary>Why a browser process ended. Every page of the browser reports it, one line is enough.</summary>
        private static void LogFailure(CoreWebView2ProcessFailedEventArgs args)
        {
            string text;
            try
            {
                text = args.ProcessFailedKind + ", reason " + args.Reason + ", exit code 0x" + args.ExitCode.ToString("X8")
                    + (string.IsNullOrEmpty(args.ProcessDescription) ? string.Empty : ", " + args.ProcessDescription)
                    + (string.IsNullOrEmpty(args.FailureSourceModulePath) ? string.Empty : ", in " + args.FailureSourceModulePath);
            }
            catch (Exception ex)
            {
                text = args.ProcessFailedKind + " (" + ex.Message + ")";
            }

            DateTime now = DateTime.UtcNow;
            if (text == _lastFailure && (now - _lastFailureTime).TotalSeconds < 5)
            {
                return;
            }

            _lastFailure = text;
            _lastFailureTime = now;
            PluginLog.Info("Browser process ended: " + text);
        }
    }
}
