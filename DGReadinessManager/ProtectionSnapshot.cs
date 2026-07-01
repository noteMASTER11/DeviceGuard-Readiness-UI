using System;
using System.Collections.Generic;

namespace DGReadinessManager
{
    internal enum StatusSeverity
    {
        Good,
        Warning,
        Bad,
        Info,
        Unknown
    }

    internal sealed class StatusItem
    {
        public StatusItem(string component, string state, string detail, StatusSeverity severity)
        {
            Component = component;
            State = state;
            Detail = detail;
            Severity = severity;
        }

        public string Component { get; private set; }
        public string State { get; private set; }
        public string Detail { get; private set; }
        public StatusSeverity Severity { get; private set; }
    }

    internal sealed class ProtectionSnapshot
    {
        private readonly List<StatusItem> items = new List<StatusItem>();

        public DateTime CapturedAt { get; set; }
        public IEnumerable<StatusItem> Items { get { return items; } }

        public void Add(string component, string state, string detail, StatusSeverity severity)
        {
            items.Add(new StatusItem(component, state, detail, severity));
        }
    }
}
