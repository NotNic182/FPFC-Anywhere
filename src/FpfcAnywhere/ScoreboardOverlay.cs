using System;
using System.IO;
using System.Linq;
using FpfcAnywhere.Core;
using UnityEngine;
using UnityEngine.Networking;

namespace FpfcAnywhere
{
    /// <summary>
    /// Pins the live scores to a corner of the desktop window. IMGUI only reaches this PC's
    /// window, so the headset and the lobby never see it, though a stream capturing the window will.
    ///
    /// ModHost leaves it disabled outside a multiplayer song, so other frames pay nothing. It is
    /// separate from ModHost so a problem in one can't stop the other: the scores keep going if the
    /// free cam stops, and a broken scoreboard never takes the camera down with it.
    /// </summary>
    internal sealed class ScoreboardOverlay : MonoBehaviour
    {
        private const float LeaderStripeWidth = 0.18f;

        // Digits are all the same width, so sizing the columns from these stops the board
        // twitching as the scores climb.
        private const string WidestScore = "8 888 888";
        private const string WidestGap = "-888 888";
        private const string WidestPoints = "888 888 pts";

        // A points list is a few lines of text. Anything this big is the wrong address.
        private const int MostPointsBytes = 262144;
        private const int PointsTimeoutSeconds = 5;

        private static readonly Color Normal = Color.white;
        private static readonly Color Plate = new Color(0f, 0f, 0f, OverlayLook.PlateOpacity);
        private static readonly Color Dimmed = new Color(1f, 1f, 1f, OverlayLook.GapOpacity);
        private static readonly Color Out = new Color(1f, 1f, 1f, OverlayLook.OutOpacity);

        private readonly ScoreboardFeed _feed = new ScoreboardFeed(new UnityScoreSource());
        private readonly Line[] _lines = Enumerable.Range(0, ScoreboardRows.MaxRows).Select(_ => new Line()).ToArray();
        private readonly GUIContent _sample = new GUIContent();
        private readonly PointsFeed _points = new PointsFeed();
        private PointsPlace _pointsPlace = PointsPlace.Off;
        private string _pointsTarget = string.Empty;
        private UnityWebRequest? _pointsRequest;
        private bool _showPoints;
        private NoticeOverlay _notices = null!;
        private GUIStyle? _nameStyle;
        private GUIStyle? _numberStyle;
        private Rect _plate;
        private Rect _leaderStripe;
        private int _lineCount;
        private int _fontSize;
        private int _windowWidth;
        private int _windowHeight;
        private int _scoreColumnChars;
        private int _gapColumnChars;
        private bool _laidOut;
        private ScreenCorner _corner = ScreenCorner.TopLeft;
        private float _scale = 1f;
        private Color _leader;

        /// <summary>Takes the corner and size from the settings. They apply from the next frame drawn.</summary>
        public void Place(ScreenCorner corner, float scale)
        {
            if (corner == _corner && scale == _scale)
            {
                return;
            }

            _corner = corner;
            _scale = scale;
            _laidOut = false;
        }

        /// <summary>
        /// Where tournament points are read from, straight from the settings. Empty turns them off,
        /// and then the board looks exactly as it does without them.
        /// </summary>
        public void ReadPointsFrom(string setting)
        {
            var (place, target) = PointsAddress.Resolve(setting);
            if (place == _pointsPlace && target == _pointsTarget)
            {
                return;
            }

            DropPointsRequest();
            _pointsPlace = place;
            _pointsTarget = target;
            _points.Clear();
            _feed.UsePoints(_points.Table);
            ModLog.Info(PointsAreOn ? "Tournament points on" : "Tournament points off");
        }

        private bool PointsAreOn => _pointsPlace == PointsPlace.Web || _pointsPlace == PointsPlace.File;

        private void Awake()
        {
            useGUILayout = false;
            enabled = false;
            _notices = GetComponent<NoticeOverlay>();

            // Unity would draw this gold as orange in a linear colour project, so it's handed over corrected.
            var linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
            _leader = new Color(
                OverlayLook.ForGui(OverlayLook.LeaderRed, linear),
                OverlayLook.ForGui(OverlayLook.LeaderGreen, linear),
                OverlayLook.ForGui(OverlayLook.LeaderBlue, linear));
        }

        private void OnEnable() => ModLog.Info("Scoreboard on");

        private void OnDisable()
        {
            DropPointsRequest();
            _feed.Reset();
            _lineCount = 0;

            // The fonts belong to the game, so a new song looks them up again.
            _nameStyle = null;
            _numberStyle = null;
            _laidOut = false;
        }

        private void Update()
        {
            TickPoints();

            try
            {
                if (_feed.Tick(Time.unscaledDeltaTime))
                {
                    Rebuild();
                }

                var failure = _feed.TakeFailure();
                if (failure != null)
                {
                    ModLog.Error("The scoreboard stopped", failure);
                    _notices.Show(OperatorNotice.ScoreboardStopped);
                }
            }
            catch (Exception exception)
            {
                GiveUp("The scoreboard stopped", exception);
            }
        }

        // Asks for the points every few seconds while a match is on. The answer arrives over later
        // frames, so nothing here waits on the network, and a failure only ever costs the points
        // column: the scores carry on, and the points already showing stay up.
        private void TickPoints()
        {
            if (!PointsAreOn)
            {
                return;
            }

            try
            {
                if (_pointsRequest != null)
                {
                    if (!_pointsRequest.isDone)
                    {
                        return;
                    }

                    var request = _pointsRequest;
                    _pointsRequest = null;
                    try
                    {
                        if (request.result != UnityWebRequest.Result.Success)
                        {
                            PointsFailed(string.IsNullOrEmpty(request.error) ? "no answer" : request.error);
                        }
                        else if (request.downloadedBytes > MostPointsBytes)
                        {
                            PointsFailed("the list is far too big to be a points list");
                        }
                        else
                        {
                            TakePoints(request.downloadHandler.text);
                        }
                    }
                    finally
                    {
                        request.Dispose();
                    }

                    return;
                }

                if (!_points.ShouldFetch(Time.unscaledTime, busy: false))
                {
                    return;
                }

                if (_pointsPlace == PointsPlace.File)
                {
                    var file = new FileInfo(_pointsTarget);
                    if (!file.Exists)
                    {
                        PointsFailed("the points file isn't there");
                    }
                    else if (file.Length > MostPointsBytes)
                    {
                        PointsFailed("the file is far too big to be a points list");
                    }
                    else
                    {
                        TakePoints(File.ReadAllText(_pointsTarget));
                    }

                    return;
                }

                _pointsRequest = UnityWebRequest.Get(_pointsTarget);
                _pointsRequest.timeout = PointsTimeoutSeconds;
                _pointsRequest.SendWebRequest();
            }
            catch (Exception exception)
            {
                DropPointsRequest();
                PointsFailed(exception.Message);
            }
        }

        private void TakePoints(string text)
        {
            if (PointsTable.LooksLikeAPage(text))
            {
                PointsFailed("the address gave back a web page, not a list. A Google Sheet has to be shared with Anyone with the link");
                return;
            }

            if (_points.Accept(text))
            {
                _feed.UsePoints(_points.Table);
                ModLog.Info($"Tournament points for {_points.Table.Count} names");
            }
        }

        // Once per run of failures, or a dropped connection would fill the log and the screen.
        private void PointsFailed(string reason)
        {
            if (_points.Fail())
            {
                ModLog.Info("Couldn't read the tournament points: " + reason);
                _notices.Show(OperatorNotice.PointsProblem);
            }
        }

        private void DropPointsRequest()
        {
            if (_pointsRequest == null)
            {
                return;
            }

            try
            {
                _pointsRequest.Abort();
                _pointsRequest.Dispose();
            }
            catch (Exception)
            {
                // Nothing to do: the request is being thrown away either way.
            }

            _pointsRequest = null;
        }

        private void Rebuild()
        {
            var rows = _feed.Rows;
            if (rows.Count != _lineCount)
            {
                ModLog.Info($"Scoreboard showing {rows.Count} players");
                _lineCount = rows.Count;
                _laidOut = false;
            }

            var showPoints = false;
            for (var index = 0; index < rows.Count; index++)
            {
                var row = rows[index];
                var line = _lines[index];

                if (line.Name.text != row.Name)
                {
                    line.Name.text = row.Name;
                    _laidOut = false;
                }

                // Points change a few times a night, so a fresh layout each time costs nothing.
                if (line.Points.text != row.Points)
                {
                    line.Points.text = row.Points;
                    _laidOut = false;
                }

                showPoints |= row.Points.Length > 0;

                line.Rank.text = row.Rank;
                line.Score.text = row.Score;
                line.Gap.text = row.Gap;

                // A number longer than its column would lose its first digits, so the column grows.
                if (row.Score.Length > _scoreColumnChars || row.Gap.Length > _gapColumnChars)
                {
                    _laidOut = false;
                }
                line.RankColor = row.IsFailed ? Out : row.IsLeader ? _leader : Normal;
                line.TextColor = row.IsFailed ? Out : Normal;
            }

            _lines[0].IsLeader = rows.Count > 0 && rows[0].IsLeader;

            // The column only exists while someone on the board has points.
            if (showPoints != _showPoints)
            {
                _showPoints = showPoints;
                _laidOut = false;
            }
        }

        private void OnGUI()
        {
            if (_lineCount == 0 || Event.current.type != EventType.Repaint)
            {
                return;
            }

            try
            {
                Draw();
            }
            catch (Exception exception)
            {
                GiveUp("Could not draw the scoreboard", exception);
            }
        }

        // This runs every frame while a match is on, so everything that can be worked out once
        // already has been. The text only changes a few times a second.
        private void Draw()
        {
            var fontSize = ScoreboardLayout.FontSize(Screen.height, _scale);
            if (!_laidOut || fontSize != _fontSize || Screen.width != _windowWidth || Screen.height != _windowHeight)
            {
                LayOut(fontSize);
            }

            var previous = GUI.color;
            GUI.color = Plate;
            GUI.DrawTexture(_plate, Texture2D.whiteTexture);

            if (_lines[0].IsLeader)
            {
                GUI.color = _leader;
                GUI.DrawTexture(_leaderStripe, Texture2D.whiteTexture);
            }

            for (var index = 0; index < _lineCount; index++)
            {
                var line = _lines[index];

                GUI.color = line.RankColor;
                GUI.Label(line.RankArea, line.Rank, _numberStyle!);

                GUI.color = line.TextColor;
                GUI.Label(line.NameArea, line.Name, _nameStyle!);
                GUI.Label(line.ScoreArea, line.Score, _numberStyle!);

                if (line.Gap.text.Length > 0)
                {
                    GUI.color = Dimmed;
                    GUI.Label(line.GapArea, line.Gap, _numberStyle!);
                }

                if (_showPoints && line.Points.text.Length > 0)
                {
                    GUI.color = line.TextColor;
                    GUI.Label(line.PointsArea, line.Points, _numberStyle!);
                }
            }

            GUI.color = previous;
        }

        private void LayOut(int fontSize)
        {
            if (_nameStyle == null || _numberStyle == null || fontSize != _fontSize)
            {
                BuildStyles(fontSize);
            }

            _fontSize = fontSize;
            _windowWidth = Screen.width;
            _windowHeight = Screen.height;
            _laidOut = true;

            var padding = NoticeLayout.Padding(fontSize);
            var columnGap = ScoreboardLayout.ColumnGap(fontSize);
            var rowHeight = ScoreboardLayout.RowHeight(fontSize);

            var rankWidth = WidthOf(_lines[_lineCount - 1].Rank.text, _numberStyle!);
            var scoreSample = ScoreboardLayout.Sample(WidestScore, _lines.Take(_lineCount).Select(line => line.Score.text));
            var gapSample = ScoreboardLayout.Sample(WidestGap, _lines.Take(_lineCount).Select(line => line.Gap.text));
            _scoreColumnChars = scoreSample.Length;
            _gapColumnChars = gapSample.Length;
            var scoreWidth = WidthOf(scoreSample, _numberStyle!);
            var gapWidth = WidthOf(gapSample, _numberStyle!);
            var widestName = _lines.Take(_lineCount).Max(line => _nameStyle!.CalcSize(line.Name).x);

            // The margin comes from the window, not the board, so a bigger board doesn't creep inwards.
            var margin = NoticeLayout.Margin(ScoreboardLayout.FontSize(_windowHeight));
            var pointsWidth = _showPoints ? WidthOf(ScoreboardLayout.Sample(WidestPoints, _lines.Take(_lineCount).Select(line => line.Points.text)), _numberStyle!) : 0f;
            var otherColumns = (padding * 2f) + rankWidth + scoreWidth + gapWidth + (columnGap * 3f) + (_showPoints ? pointsWidth + columnGap : 0f);
            var nameWidth = ScoreboardLayout.NameWidth(widestName, _windowWidth, fontSize, otherColumns, margin);
            var plateWidth = otherColumns + nameWidth;
            var plateHeight = (rowHeight * _lineCount) + (padding * 2f);
            var origin = ScoreboardLayout.PlateOrigin(_corner, _windowWidth, _windowHeight, plateWidth, plateHeight, margin);
            _plate = new Rect(origin.Left, origin.Top, plateWidth, plateHeight);
            _leaderStripe = new Rect(origin.Left, origin.Top + padding, fontSize * LeaderStripeWidth, rowHeight);

            var rankLeft = origin.Left + padding;
            var nameLeft = rankLeft + rankWidth + columnGap;
            var scoreLeft = nameLeft + nameWidth + columnGap;
            var gapLeft = scoreLeft + scoreWidth + columnGap;
            var pointsLeft = gapLeft + gapWidth + columnGap;

            for (var index = 0; index < _lineCount; index++)
            {
                var top = origin.Top + padding + (rowHeight * index);
                var line = _lines[index];
                line.RankArea = new Rect(rankLeft, top, rankWidth, rowHeight);
                line.NameArea = new Rect(nameLeft, top, nameWidth, rowHeight);
                line.ScoreArea = new Rect(scoreLeft, top, scoreWidth, rowHeight);
                line.GapArea = new Rect(gapLeft, top, gapWidth, rowHeight);
                line.PointsArea = new Rect(pointsLeft, top, pointsWidth, rowHeight);
            }
        }

        private float WidthOf(string text, GUIStyle style)
        {
            _sample.text = text;
            return style.CalcSize(_sample).x;
        }

        private void BuildStyles(int fontSize)
        {
            _nameStyle = StyleFor(GameFonts.Text, fontSize, TextAnchor.MiddleLeft);
            _numberStyle = StyleFor(GameFonts.Figures, fontSize, TextAnchor.MiddleRight);
        }

        // Rich text stays off because the names come from other players, and a name like
        // <size=500> must not be able to take over a broadcast.
        private static GUIStyle StyleFor(Font? font, int fontSize, TextAnchor alignment)
        {
            var style = new GUIStyle(GUI.skin.label)
            {
                font = font,
                fontSize = fontSize,
                alignment = alignment,
                clipping = TextClipping.Clip,
                richText = false,
                wordWrap = false,
                margin = new RectOffset(),
                padding = new RectOffset(),
            };
            style.normal.textColor = Color.white;
            return style;
        }

        // This would otherwise repeat every frame and fill the log during a match.
        private void GiveUp(string message, Exception exception)
        {
            enabled = false;
            ModLog.Error(message, exception);
            _notices.Show(OperatorNotice.ScoreboardStopped);
        }

        private sealed class Line
        {
            public readonly GUIContent Rank = new GUIContent();
            public readonly GUIContent Name = new GUIContent();
            public readonly GUIContent Score = new GUIContent();
            public readonly GUIContent Gap = new GUIContent();
            public readonly GUIContent Points = new GUIContent();
            public Rect PointsArea;
            public Rect RankArea;
            public Rect NameArea;
            public Rect ScoreArea;
            public Rect GapArea;
            public Color RankColor;
            public Color TextColor;
            public bool IsLeader;
        }
    }
}
