using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace FpfcAnywhere.Core
{
    public enum PointsPlace
    {
        Off,
        Web,
        File,
        Invalid,
    }

    /// <summary>
    /// Where the tournament points are read from. Moderators keep them somewhere outside the game,
    /// most likely a Google Sheet, so the mod never has to work out who won a round.
    /// </summary>
    public static class PointsAddress
    {
        private static readonly Regex GoogleSheet = new Regex(@"^https://docs\.google\.com/spreadsheets/d/([A-Za-z0-9_-]+)(/|$)", RegexOptions.IgnoreCase);
        private static readonly Regex Tab = new Regex(@"[#?&]gid=(\d+)");

        public static (PointsPlace Place, string Target) Resolve(string? setting)
        {
            var text = (setting ?? string.Empty).Trim().Trim('"').Trim();
            if (text.Length == 0)
            {
                return (PointsPlace.Off, string.Empty);
            }

            if (text.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                // People paste the link from the address bar, which opens the editor. The same sheet
                // as plain text is at /export. A link that already asks for that is left alone.
                var sheet = GoogleSheet.Match(text);
                if (sheet.Success && sheet.Groups[1].Value != "e" && !AsksForText(text))
                {
                    var tab = Tab.Match(text);
                    return (PointsPlace.Web, "https://docs.google.com/spreadsheets/d/" + sheet.Groups[1].Value + "/export?format=csv" + (tab.Success ? "&gid=" + tab.Groups[1].Value : string.Empty));
                }

                return (PointsPlace.Web, text);
            }

            return IsFullPath(text) ? (PointsPlace.File, text) : (PointsPlace.Invalid, string.Empty);
        }

        private static bool AsksForText(string link) =>
            link.IndexOf("/export", StringComparison.OrdinalIgnoreCase) >= 0
            || link.IndexOf("/pub", StringComparison.OrdinalIgnoreCase) >= 0
            || link.IndexOf("/gviz", StringComparison.OrdinalIgnoreCase) >= 0;

        // C:\folder\file or a network share. Anything shorter could be a typo for a web address.
        private static bool IsFullPath(string text)
        {
            const char Slash = (char)92;
            if (text.Length < 4 || text.IndexOf("://", StringComparison.Ordinal) >= 0)
            {
                return false;
            }

            var drive = char.IsLetter(text[0]) && text[1] == ':' && (text[2] == Slash || text[2] == '/');
            var share = text[0] == Slash && text[1] == Slash;
            return drive || share;
        }
    }

    /// <summary>
    /// Tournament points by player name. The text is whatever a moderator typed into a sheet, so
    /// anything that doesn't read as a name and a number is skipped, and nothing here can throw.
    /// </summary>
    public sealed class PointsTable
    {
        public const int MaxNames = 200;
        public const int MostPoints = 999999999;

        private const int MaxCharacters = 65536;
        private const int MaxLines = 2000;

        public static readonly PointsTable Empty = new PointsTable(new Dictionary<string, int>());

        // "Nic = 15,000". Only when nothing before the = looks like a sheet row.
        private static readonly Regex Assignment = new Regex(@"^([^,""]*)=\s*([-+]?\d[\d .,'\u00A0]*[kK]?)\s*$");

        private readonly Dictionary<string, int> _points;

        private PointsTable(Dictionary<string, int> points)
        {
            _points = points;
        }

        public int Count => _points.Count;

        /// <summary>A sign-in page or an error page, which is what a sheet that isn't shared gives back.</summary>
        public static bool LooksLikeAPage(string? text) => text != null && text.TrimStart('\uFEFF', ' ', '\t', '\r', '\n').StartsWith("<", StringComparison.Ordinal);

        public static PointsTable Parse(string? text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return Empty;
            }

            var all = text!.Length > MaxCharacters ? text.Substring(0, MaxCharacters) : text;
            var sums = new Dictionary<string, long>(StringComparer.Ordinal);
            var seen = 0;
            foreach (var raw in all.Split('\n'))
            {
                if (++seen > MaxLines)
                {
                    break;
                }

                var line = raw.Trim().TrimStart('\uFEFF').Trim();
                if (line.Length == 0 || !TrySplit(line, out var name, out var amount) || !TryPoints(amount, out var value))
                {
                    continue;
                }

                var key = Key(name);
                if (key == null || (!sums.ContainsKey(key) && sums.Count >= MaxNames))
                {
                    continue;
                }

                // A name listed more than once adds up, so moderators can add a row per round.
                sums.TryGetValue(key, out var sum);
                sums[key] = Math.Max(Math.Min(sum + value, MostPoints), -MostPoints);
            }

            if (sums.Count == 0)
            {
                return Empty;
            }

            var points = new Dictionary<string, int>(sums.Count, StringComparer.Ordinal);
            foreach (var pair in sums)
            {
                points[pair.Key] = (int)pair.Value;
            }

            return new PointsTable(points);
        }

        public bool TryGet(string? playerName, out int points)
        {
            points = 0;
            var key = Key(playerName);
            return key != null && _points.TryGetValue(key, out points);
        }

        public bool SameAs(PointsTable other)
        {
            if (other._points.Count != _points.Count)
            {
                return false;
            }

            foreach (var pair in _points)
            {
                if (!other._points.TryGetValue(pair.Key, out var theirs) || theirs != pair.Value)
                {
                    return false;
                }
            }

            return true;
        }

        // A name is matched the way it shows on the board, without minding capitals.
        private static string? Key(string? name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            var shown = ScoreboardRows.CleanName(name);
            return shown == ScoreboardRows.NoName ? null : shown.ToUpperInvariant();
        }

        private static bool TrySplit(string line, out string name, out string amount)
        {
            name = string.Empty;
            amount = string.Empty;

            var tab = line.IndexOf('\t');
            if (tab >= 0)
            {
                name = line.Substring(0, tab);
                var rest = line.Substring(tab + 1);
                var next = rest.IndexOf('\t');
                amount = next >= 0 ? rest.Substring(0, next) : rest;
                return true;
            }

            var assignment = Assignment.Match(line);
            if (assignment.Success)
            {
                name = assignment.Groups[1].Value;
                amount = assignment.Groups[2].Value;
                return true;
            }

            var fields = Fields(line);
            if (fields.Count < 2)
            {
                return false;
            }

            name = fields[0];
            amount = fields[1];
            return true;
        }

        // The first two cells of a sheet row. Cells with a comma in them arrive in quotes.
        private static List<string> Fields(string line)
        {
            var fields = new List<string>(2);
            var field = new StringBuilder();
            var quoted = false;
            for (var index = 0; index < line.Length && fields.Count < 2; index++)
            {
                var character = line[index];
                if (quoted)
                {
                    if (character != '"')
                    {
                        field.Append(character);
                    }
                    else if (index + 1 < line.Length && line[index + 1] == '"')
                    {
                        field.Append('"');
                        index++;
                    }
                    else
                    {
                        quoted = false;
                    }
                }
                else if (character == '"')
                {
                    quoted = true;
                }
                else if (character == ',')
                {
                    fields.Add(field.ToString().Trim());
                    field.Clear();
                }
                else
                {
                    field.Append(character);
                }
            }

            if (fields.Count < 2)
            {
                fields.Add(field.ToString().Trim());
            }

            return fields;
        }

        // 15000, 15,000, 15 000, 15.000, 15k and 12.5k all mean what a person would expect.
        private static bool TryPoints(string amount, out long value)
        {
            value = 0;
            var text = amount.Trim();
            var thousands = text.EndsWith("k", StringComparison.OrdinalIgnoreCase);
            if (thousands)
            {
                text = text.Substring(0, text.Length - 1).TrimEnd();
            }

            var negative = text.StartsWith("-", StringComparison.Ordinal);
            if (negative || text.StartsWith("+", StringComparison.Ordinal))
            {
                text = text.Substring(1).TrimStart();
            }

            if (text.Length == 0 || text[0] < '0' || text[0] > '9')
            {
                return false;
            }

            decimal number;
            if (thousands)
            {
                if (!decimal.TryParse(text.Replace(',', '.').Replace(" ", string.Empty), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out number))
                {
                    return false;
                }

                number *= 1000m;
            }
            else
            {
                var digits = new StringBuilder(text.Length);
                foreach (var character in text)
                {
                    if (character >= '0' && character <= '9')
                    {
                        digits.Append(character);
                    }
                    else if (character != ' ' && character != ',' && character != '.' && character != '\u00A0' && character != '\'')
                    {
                        return false;
                    }
                }

                number = digits.Length > 12 ? MostPoints : decimal.Parse(digits.ToString(), CultureInfo.InvariantCulture);
            }

            var whole = (long)Math.Min(Math.Round(number), MostPoints);
            value = negative ? -whole : whole;
            return true;
        }
    }

    /// <summary>
    /// Decides when to ask for the points again and remembers the last good answer. A sheet that
    /// can't be reached mid-match keeps the points already showing.
    /// </summary>
    public sealed class PointsFeed
    {
        public const float RefreshSeconds = 5f;

        private float? _lastAsked;
        private bool _failing;

        public PointsTable Table { get; private set; } = PointsTable.Empty;

        public bool ShouldFetch(float now, bool busy)
        {
            if (busy)
            {
                return false;
            }

            if (_lastAsked is float last && now >= last && now - last < RefreshSeconds)
            {
                return false;
            }

            _lastAsked = now;
            return true;
        }

        /// <summary>Returns true when the points changed.</summary>
        public bool Accept(string? text)
        {
            _failing = false;
            var table = PointsTable.Parse(text);
            if (table.SameAs(Table))
            {
                return false;
            }

            Table = table;
            return true;
        }

        /// <summary>Returns true for the first failure in a row, so a bad connection is reported once.</summary>
        public bool Fail()
        {
            var first = !_failing;
            _failing = true;
            return first;
        }

        public void Clear()
        {
            Table = PointsTable.Empty;
            _lastAsked = null;
            _failing = false;
        }
    }
}
