using System;

namespace RelativeProxy
{
    // Keep the worker's wire codes separate from their interpretation in the UI.
    internal sealed class SessionStatus
    {
        public string Code { get; private set; } = "OFF";
        public bool HasBeenOnline { get; private set; }

        public bool IsWarning =>
            Code == "ERROR" || Code == "HELD" || Code == "UNSAFE" || Code == "RECOVER" || Code == "DEGRADED";

        public bool GuardActive =>
            Code == "GUARD" || Code == "AUTH" || Code == "STARTING" || Code == "ONLINE" || Code == "HELD";

        public void BeginSession()
        {
            HasBeenOnline = false;
        }

        public void SetCode(string code)
        {
            Code = code;
            if (code == "ONLINE")
                HasBeenOnline = true;
        }

        public bool RequiresRecovery(Exception failure)
        {
            // A worker can disappear after arming WFP but before reaching ONLINE.
            return !(failure is DisplayError) || HasBeenOnline ||
                Code == "GUARD" || Code == "AUTH" || Code == "STARTING" || Code == "DEGRADED";
        }

        public static bool IsTerminal(string code) =>
            code == "STOPPED" || code == "ERROR" || code == "RECOVER";
    }
}
