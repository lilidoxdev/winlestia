#if WINLESTIA_SELFTEST
// Au repos : ce qui réveille le fil d'interface (messages de Windows et travaux du répartiteur) et ce qu'il consomme vraiment.
// Les cycles sont exacts ; le temps processeur de Windows, lui, avance par pas de 15,6 ms.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace WinlestiaFiles;

public sealed partial class MainWindow
{
    [DllImport("kernel32.dll")] static extern bool QueryProcessCycleTime(IntPtr process, out ulong cycles);
    [DllImport("kernel32.dll")] static extern bool QueryThreadCycleTime(IntPtr thread, out ulong cycles);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentThread();

    sealed class IdleWakes
    {
        const double Million = 1e6;
        static readonly FieldInfo? method = typeof(DispatcherOperation).GetField("_method", BindingFlags.NonPublic | BindingFlags.Instance);
        static readonly FieldInfo? args = typeof(DispatcherOperation).GetField("_args", BindingFlags.NonPublic | BindingFlags.Instance);
        static readonly FieldInfo? tick = typeof(DispatcherTimer).GetField("Tick", BindingFlags.NonPublic | BindingFlags.Instance);
        readonly Dictionary<string, int> seen = new();
        readonly ulong process, thread;
        public bool Mouse => seen.ContainsKey("msg 0200") || seen.ContainsKey("msg 00A0");   // la vraie souris est passée sur la fenêtre

        public IdleWakes()
        {
            ComponentDispatcher.ThreadFilterMessage += Message;
            Dispatcher.CurrentDispatcher.Hooks.OperationStarted += Operation;
            QueryProcessCycleTime(-1, out process);
            QueryThreadCycleTime(GetCurrentThread(), out thread);
        }

        void Add(string key) => seen[key] = seen.GetValueOrDefault(key) + 1;

        void Message(ref MSG msg, ref bool handled) => Add($"msg {msg.message:X4}");

        void Operation(object sender, DispatcherHookEventArgs e)
        {
            var call = (method?.GetValue(e.Operation) as Delegate)?.Method;
            if (args?.GetValue(e.Operation) is DispatcherTimer timer)
                call = (tick?.GetValue(timer) as Delegate)?.Method;
            Add($"op {call?.DeclaringType?.Name}.{call?.Name}");
        }

        public string Stop()
        {
            QueryProcessCycleTime(-1, out var p);
            QueryThreadCycleTime(GetCurrentThread(), out var t);
            ComponentDispatcher.ThreadFilterMessage -= Message;
            Dispatcher.CurrentDispatcher.Hooks.OperationStarted -= Operation;
            return $"process {(p - process) / Million:F1} Mcycles, UI thread {(t - thread) / Million:F1} Mcycles; " +
                string.Join(", ", seen.OrderByDescending(s => s.Value).Select(s => $"{s.Key} x{s.Value}"));
        }
    }
}
#endif
