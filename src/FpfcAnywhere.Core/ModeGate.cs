using System;
using System.Collections.Generic;
using System.Linq;

namespace FpfcAnywhere.Core
{
    public enum GateDecision
    {
        Run,
        NoFpfcArgument,
        UnsupportedVersion,
    }

    /// <summary>Decides at startup whether the mod runs at all.</summary>
    public static class ModeGate
    {
        /// <summary>The newest version the safety checks were repeated on.</summary>
        public const string SupportedVersion = "1.47.0";

        /// <summary>
        /// Every version the checks were done on. 1.46.0 and 1.47.0 left the code this mod reads
        /// untouched, so one build covers all three.
        /// </summary>
        public static readonly string[] SupportedVersions = { SupportedVersion, "1.46.0", "1.45.3" };

        /// <summary>The versions as a person would say them: "1.47.0, 1.46.0 or 1.45.3".</summary>
        public static string SupportedText =>
            SupportedVersions.Length == 1
                ? SupportedVersions[0]
                : string.Join(", ", SupportedVersions.Take(SupportedVersions.Length - 1)) + " or " + SupportedVersions[SupportedVersions.Length - 1];

        private static readonly string[] FpfcArguments = { "fpfc", "-fpfc" };

        /// <summary>
        /// The mod only runs under FPFC, because the game skips its headset-off pause only there.
        /// It also refuses unchecked versions: an update could move what gets sent to other
        /// players, and the safety checks would have to be repeated.
        /// </summary>
        public static GateDecision Evaluate(IReadOnlyList<string> arguments, string gameVersion)
        {
            if (!arguments.Any(argument => FpfcArguments.Contains(argument, StringComparer.Ordinal)))
            {
                return GateDecision.NoFpfcArgument;
            }

            var isSupported = SupportedVersions.Any(version => gameVersion == version
                || gameVersion.StartsWith(version + "_", StringComparison.Ordinal));

            return isSupported ? GateDecision.Run : GateDecision.UnsupportedVersion;
        }
    }
}
