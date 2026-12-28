using Redline.Events;
using Redline.Racing;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Redline.UI
{
    /// <summary>In a race: position, lap, time, gaps, warnings, the countdown and name tags. Also the marker prompt.</summary>
    public class RaceHud
    {
        const float TagRange = 70f;
        const int Tags = 5;

        readonly RaceManager races;
        readonly RectTransform area;
        readonly GameObject board, prompt;
        readonly TextMeshProUGUI position, lap, time, ahead, behind, warning, countdown, promptText, elimination;
        readonly RectTransform[] tags = new RectTransform[Tags];
        readonly TextMeshProUGUI[] tagNames = new TextMeshProUGUI[Tags];
        readonly Image[] tagDots = new Image[Tags];
        readonly Racer[] tagged = new Racer[Tags];
        float goLeft, refresh;
        int offered = -1, shownCount = -1;
        RaceState last;

        public bool Visible => board.activeSelf;
        public string PositionText => position.GetParsedText();
        public string WarningText => warning.gameObject.activeSelf ? warning.text : "";

        public RaceHud(RectTransform full, RectTransform safe, TMP_FontAsset font, RaceManager races)
        {
            this.races = races;
            area = full;

            for (int i = 0; i < Tags; i++)
            {
                tags[i] = UiKit.Centre("Tag", full, 0f, 0f, 130f, 30f);
                UiKit.Image(UiKit.Centre("Back", tags[i], 0f, 0f, 130f, 30f), UiKit.Rounded, UiKit.Panel);
                tagDots[i] = UiKit.Image(UiKit.Centre("Dot", tags[i], -48f, 0f, 16f, 16f), UiKit.Disc, Color.white);
                tagNames[i] = UiKit.Text(UiKit.Centre("Name", tags[i], 8f, 0f, 100f, 26f), font, 18f, UiKit.White);
                tags[i].gameObject.SetActive(false);
            }

            RectTransform b = UiKit.Rect("RaceBoard", safe, new Vector2(0f, 1f), new Vector2(40f, -28f), new Vector2(330f, 250f));
            UiKit.Image(b, UiKit.Rounded, UiKit.Panel);
            position = UiKit.Text(UiKit.Centre("Position", b, 0f, 68f, 300f, 100f), font, 92f, UiKit.White);
            lap = UiKit.Text(UiKit.Centre("Lap", b, 0f, 2f, 300f, 30f), font, 24f, UiKit.Red);
            time = UiKit.Text(UiKit.Centre("Time", b, 0f, -34f, 300f, 36f), font, 32f, UiKit.White);
            ahead = UiKit.Text(UiKit.Centre("Ahead", b, 0f, -72f, 300f, 26f), font, 21f, UiKit.White);
            behind = UiKit.Text(UiKit.Centre("Behind", b, 0f, -102f, 300f, 26f), font, 21f, UiKit.White);
            board = b.gameObject;

            Vector2 top = new Vector2(0.5f, 1f);
            elimination = UiKit.Text(UiKit.Rect("Elimination", safe, top, new Vector2(0f, -30f), new Vector2(700f, 44f)), font, 34f, UiKit.White);
            elimination.outlineWidth = 0.2f;
            elimination.outlineColor = new Color32(20, 20, 20, 255);
            warning = UiKit.Text(UiKit.Rect("Warning", safe, top, new Vector2(0f, -86f), new Vector2(900f, 56f)), font, 46f, UiKit.Red);
            warning.outlineWidth = 0.25f;
            warning.outlineColor = new Color32(20, 20, 20, 255);
            countdown = UiKit.Text(UiKit.Centre("Countdown", safe, 0f, 120f, 700f, 220f), font, 180f, UiKit.White);
            countdown.outlineWidth = 0.2f;
            countdown.outlineColor = new Color32(20, 20, 20, 255);

            RectTransform q = UiKit.Rect("RacePrompt", safe, new Vector2(0.5f, 0f), new Vector2(0f, 200f), new Vector2(620f, 60f));
            UiKit.Image(q, UiKit.Rounded, UiKit.Panel);
            promptText = UiKit.Text(UiKit.Centre("Text", q, 0f, 0f, 600f, 50f), font, 28f, UiKit.White);
            prompt = q.gameObject;

            board.SetActive(false);
            prompt.SetActive(false);
            warning.gameObject.SetActive(false);
            elimination.gameObject.SetActive(false);
            countdown.gameObject.SetActive(false);
        }

        public void Tick(Camera camera, float dt)
        {
            RaceState state = races.State;
            if (state == RaceState.Idle ? races.Offered != offered : offered >= 0)
            {
                offered = state == RaceState.Idle ? races.Offered : -1;
                prompt.SetActive(offered >= 0);
                if (offered >= 0) promptText.text = $"<color=#EE292E>E</color>  Races: {races.Routes[offered].title}";
            }

            TickCountdown(state, dt);
            Racer player = races.Player;
            bool racing = state != RaceState.Idle && player != null;
            if (board.activeSelf != racing) board.SetActive(racing);
            TickTags(camera, racing);
            if (!racing)
            {
                Show(warning, null);
                Show(elimination, null);
                return;
            }

            // Text changes ten times a second: enough to read, and no garbage every frame.
            if ((refresh -= dt) > 0f && state == last) return;
            refresh = 0.1f;
            last = state;

            position.text = $"{races.PlayerPosition}<size=40%>/{races.Racers.Count}</size>";
            lap.text = races.Mode == RaceMode.Elimination ? "ELIMINATION" : races.Route.closed
                ? $"LAP {races.Lap}/{races.Route.laps}" : races.Route.title.ToUpperInvariant();
            time.text = EventManager.FormatTime(player.finished ? player.finishTime : races.RaceTime);
            Line(ahead, -1, "Ahead", "-");
            Line(behind, 1, "Behind", "+");

            string text = state != RaceState.Running ? null
                : races.WrongWay ? "WRONG WAY"
                : player.missed ? "CHECKPOINT MISSED - GO BACK"
                : races.PlayerIsLast ? "YOU ARE LAST!" : null;
            Show(warning, text);
            Show(elimination, races.Mode == RaceMode.Elimination && state == RaceState.Running
                ? $"Last car out in <color=#EE292E>{Mathf.CeilToInt(races.EliminationIn)}</color>" : null);
        }

        static void Show(TextMeshProUGUI label, string text)
        {
            if (label.gameObject.activeSelf != (text != null)) label.gameObject.SetActive(text != null);
            if (text != null && label.text != text) label.text = text;
        }

        void Line(TextMeshProUGUI label, int step, string word, string sign)
        {
            float gap = races.Gap(step);
            int at = races.PlayerPosition - 1 + step;
            bool exists = at >= 0 && at < races.Standings.Count && !races.Standings[at].eliminated;
            label.text = !exists ? "" : gap < 0f ? $"{word}  {races.Standings[at].name}"
                : $"{word}  {races.Standings[at].name}  {sign}{gap:F1} s";
        }

        void TickCountdown(RaceState state, float dt)
        {
            if (state == RaceState.Countdown)
            {
                int now = Mathf.CeilToInt(races.Countdown);
                if (now != shownCount) countdown.SetText("{0}", shownCount = now);
                countdown.gameObject.SetActive(true);
                goLeft = 0f;
                return;
            }
            if (shownCount > 0 && state == RaceState.Running)
            {
                shownCount = 0;
                goLeft = 0.8f;
                countdown.SetText("GO");
                return;
            }
            if (goLeft > 0f) goLeft -= dt;
            bool finish = state == RaceState.Finished;
            if (finish && shownCount != -2) { shownCount = -2; countdown.SetText("FINISH"); }
            if (!finish && shownCount == -2) shownCount = -1;
            if (state == RaceState.Idle) shownCount = -1;
            bool on = finish || goLeft > 0f && state != RaceState.Idle;
            if (countdown.gameObject.activeSelf != on) countdown.gameObject.SetActive(on);
        }

        void TickTags(Camera camera, bool racing)
        {
            int used = 0;
            if (racing)
                foreach (Racer r in races.Racers)
                {
                    if (r.isPlayer || !r.active || used >= Tags) continue;
                    Vector3 world = r.car.transform.position + Vector3.up * 1.9f;
                    if ((world - camera.transform.position).sqrMagnitude > TagRange * TagRange) continue;
                    Vector3 view = camera.WorldToViewportPoint(world);
                    if (view.z <= 0f || view.x < 0f || view.x > 1f || view.y < 0f || view.y > 1f) continue;
                    RectTransform tag = tags[used];
                    var at = new Vector2((view.x - 0.5f) * area.rect.width, (view.y - 0.5f) * area.rect.height);
                    // Cars close together: stack their tags instead of printing one over another.
                    for (int pass = 0; pass < used; pass++)
                        for (int k = 0; k < used; k++)
                        {
                            Vector2 other = tags[k].anchoredPosition;
                            if (Mathf.Abs(at.x - other.x) < 134f && Mathf.Abs(at.y - other.y) < 32f) at.y = other.y + 32f;
                        }
                    tag.anchoredPosition = at;
                    if (tagged[used] != r)
                    {
                        tagged[used] = r;
                        tagNames[used].text = r.name;
                        tagDots[used].color = r.colour;
                    }
                    if (!tag.gameObject.activeSelf) tag.gameObject.SetActive(true);
                    used++;
                }
            for (int i = used; i < Tags; i++)
                if (tags[i].gameObject.activeSelf) tags[i].gameObject.SetActive(false);
        }
    }
}
