using System;

namespace ProbablyTheLatest.Services
{
    /// <summary>Progress lines shown in the window. Steps throw on failure; Warn is for things worth a look.</summary>
    public sealed class Log
    {
        private readonly Action<string, LogKind> _write;

        public Log(Action<string, LogKind> write)
        {
            _write = write;
        }

        public void Step(string text) => _write(text, LogKind.Step);
        public void Info(string text) => _write("  " + text, LogKind.Info);
        public void Warn(string text) => _write("  ! " + text, LogKind.Warning);
        public void Error(string text) => _write("  X " + text, LogKind.Error);
        public void Ok(string text) => _write(text, LogKind.Success);
    }

    public enum LogKind
    {
        Info,
        Step,
        Warning,
        Error,
        Success,
    }
}
