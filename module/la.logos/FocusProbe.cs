#nullable disable
using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using Logos.Core;

namespace CasuDeck.LaLogos;

// editable-focus probe: ui automation focused element +
// win32 caret, reduced to FocusFacts for the pure
// classifier in Logos.Core. uia calls into another
// process can hang when that process is hung, so the
// probe runs on a threadpool thread under a hard budget
// and a timeout reads as uncertain — the gate's
// fallback, never a wedged press. single-flight: a
// probe still running from an earlier press makes the
// next one uncertain immediately instead of stacking
// hung threads. the ~500ms pre-roll buffer covers the
// budget, so gating the press does not clip the first
// word.
internal static class FocusProbe
{
    public const int BudgetMs = 200;

    private static int _inFlight;

    public static FocusDecision Probe()
    {
        if (Interlocked.Exchange(ref _inFlight, 1) == 1)
            return FocusGate.Classify(FocusFacts.Failed());
        var task = Task.Run(() =>
        {
            try
            {
                return ReadFacts();
            }
            finally
            {
                Interlocked.Exchange(ref _inFlight, 0);
            }
        });
        try
        {
            if (task.Wait(BudgetMs))
                return FocusGate.Classify(task.Result);
        }
        catch
        {
            // faulted probe = uncertain, same as timeout
        }
        // observe the abandoned task so a late fault
        // never surfaces as an unobserved exception.
        _ = task.ContinueWith(
            t => { _ = t.Exception; },
            TaskContinuationOptions.OnlyOnFaulted);
        return FocusGate.Classify(FocusFacts.Failed());
    }

    private static FocusFacts ReadFacts()
    {
        var hasCaret = ForegroundHasCaret();
        AutomationElement element;
        try
        {
            element = AutomationElement.FocusedElement;
        }
        catch
        {
            return FocusFacts.Failed() with
            {
                HasCaret = hasCaret,
                ProbeFailed = !hasCaret,
            };
        }
        if (element == null)
            return FocusFacts.Failed() with
            {
                HasCaret = hasCaret,
                ProbeFailed = !hasCaret,
            };
        var current = element.Current;
        var hasValue = element.TryGetCurrentPattern(
            ValuePattern.Pattern, out var valueObj);
        bool? valueReadOnly = hasValue
            ? ((ValuePattern)valueObj).Current.IsReadOnly
            : null;
        var hasText = element.TryGetCurrentPattern(
            TextPattern.Pattern, out _);
        return new FocusFacts(
            current.ControlType?.ProgrammaticName ?? "",
            current.ClassName ?? "",
            current.IsEnabled,
            hasValue,
            valueReadOnly,
            hasText,
            hasCaret,
            ProbeFailed: false);
    }

    // caret in the foreground thread: something there is
    // accepting typed text even when uia cannot see it
    // (custom editors, some terminals).
    private static bool ForegroundHasCaret()
    {
        try
        {
            var hwnd = Native.GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return false;
            var thread = Native.GetWindowThreadProcessId(
                hwnd, out _);
            var info = new GUITHREADINFO
            {
                cbSize = Marshal.SizeOf<GUITHREADINFO>(),
            };
            return GetGUIThreadInfo(thread, ref info)
                && info.hwndCaret != IntPtr.Zero;
        }
        catch
        {
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GUITHREADINFO
    {
        public int cbSize;
        public uint flags;
        public IntPtr hwndActive;
        public IntPtr hwndFocus;
        public IntPtr hwndCapture;
        public IntPtr hwndMenuOwner;
        public IntPtr hwndMoveSize;
        public IntPtr hwndCaret;
        public RECT rcCaret;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int left;
        public int top;
        public int right;
        public int bottom;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetGUIThreadInfo(
        uint idThread, ref GUITHREADINFO lpgui);
}
