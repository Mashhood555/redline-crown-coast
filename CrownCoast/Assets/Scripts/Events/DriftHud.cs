using Redline.Events;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Redline.UI
{
    /// <summary>In a drift event: total, the drift in hand, multiplier, time left, the ranking and the countdown.</summary>
    public class DriftHud
    {
        readonly DriftEventManager drift;
        readonly GameObject board, ranks;
        readonly TextMeshProUGUI total, current, time, countdown, warning, tandem;
        readonly TextMeshProUGUI[] names = new TextMeshProUGUI[6], scores = new TextMeshProUGUI[6];
        readonly Image[] rows = new Image[6], dots = new Image[6];
        float refresh, goLeft;
        int shownCount = -1;

        public bool Visible => board.activeSelf;
        public bool RankingVisible => ranks.activeSelf;
        public string TotalText => total.text;
        public bool TandemVisible => tandem.gameObject.activeSelf;

        public DriftHud(RectTransform safe, TMP_FontAsset font, DriftEventManager drift)
        {
            this.drift = drift;
            RectTransform b = UiKit.Rect("DriftBoard", safe, new Vector2(0f, 1f), new Vector2(40f, -28f), new Vector2(330f, 210f));
            UiKit.Image(b, UiKit.Rounded, UiKit.Panel);
            time = UiKit.Text(UiKit.Centre("Time", b, 0f, 72f, 300f, 36f), font, 32f, UiKit.White);
            total = UiKit.Text(UiKit.Centre("Total", b, 0f, 8f, 310f, 90f), font, 78f, UiKit.White);
            current = UiKit.Text(UiKit.Centre("Current", b, 0f, -68f, 310f, 40f), font, 30f, UiKit.Red);
            board = b.gameObject;

            RectTransform r = UiKit.Rect("DriftRanking", safe, new Vector2(1f, 1f), new Vector2(-40f, -28f), new Vector2(340f, 320f));
            UiKit.Image(r, UiKit.Rounded, UiKit.Panel);
            UiKit.Text(UiKit.Centre("Heading", r, 0f, 132f, 320f, 30f), font, 22f, UiKit.Red).text = "LIVE SCORES";
            for (int i = 0; i < 6; i++)
            {
                RectTransform row = UiKit.Centre("Row" + i, r, 0f, 88f - i * 44f, 310f, 38f);
                rows[i] = UiKit.Image(row, UiKit.Rounded, new Color(1f, 1f, 1f, 0.05f));
                dots[i] = UiKit.Image(UiKit.Centre("Dot", row, -132f, 0f, 18f, 18f), UiKit.Disc, Color.white);
                names[i] = UiKit.Text(UiKit.Centre("Name", row, -40f, 0f, 140f, 30f), font, 22f, UiKit.White, TextAlignmentOptions.Left);
                scores[i] = UiKit.Text(UiKit.Centre("Score", row, 90f, 0f, 110f, 30f), font, 22f, UiKit.White, TextAlignmentOptions.Right);
            }
            ranks = r.gameObject;

            warning = UiKit.Text(UiKit.Rect("DriftWarning", safe, new Vector2(0.5f, 1f), new Vector2(0f, -86f), new Vector2(900f, 56f)),
                font, 46f, UiKit.Red);
            tandem = UiKit.Text(UiKit.Rect("DriftTandem", safe, new Vector2(0.5f, 0f), new Vector2(0f, 250f), new Vector2(900f, 80f)),
                font, 58f, new Color(0.25f, 1f, 0.45f));
            tandem.text = "TANDEM  x1.5";
            countdown = UiKit.Text(UiKit.Centre("DriftCountdown", safe, 0f, 120f, 700f, 220f), font, 180f, UiKit.White);
            foreach (TextMeshProUGUI t in new[] { warning, countdown, tandem })
            {
                t.outlineWidth = 0.2f;
                t.outlineColor = new Color32(20, 20, 20, 255);
                t.gameObject.SetActive(false);
            }
            board.SetActive(false);
            ranks.SetActive(false);
        }

        public void Tick(float dt)
        {
            DriftState state = drift.State;
            bool on = state != DriftState.Idle;
            if (board.activeSelf != on) { board.SetActive(on); refresh = 0f; }
            if (ranks.activeSelf != on) ranks.SetActive(on);
            bool together = state == DriftState.Running && drift.TandemActive;
            if (tandem.gameObject.activeSelf != together) tandem.gameObject.SetActive(together);
            TickCountdown(state, dt);
            bool missed = state == DriftState.Running && drift.Missed;
            bool waiting = state == DriftState.Waiting;
            if (warning.gameObject.activeSelf != (missed || waiting)) warning.gameObject.SetActive(missed || waiting);
            string message = waiting ? "WAITING FOR THE RIVALS" : "OFF ROUTE - GO BACK";
            if ((missed || waiting) && warning.text != message) warning.text = message;
            if (!on || (refresh -= dt) > 0f) return;
            refresh = 0.1f;     // ten times a second: no garbage every frame

            int left = Mathf.CeilToInt(drift.TimeLeft);
            time.SetText("TIME  {0}:{1:00}", (float)(left / 60), (float)(left % 60));
            total.SetText("{0}", drift.Total);
            float held = drift.Scorer.Current;
            if (held > 0f) current.SetText("+{0}   x{1:1}", (float)Mathf.RoundToInt(held), (float)drift.Scorer.Multiplier);
            else current.SetText("DRIFT!");
            for (int i = 0; i < 6; i++)
            {
                GameObject row = rows[i].gameObject;
                if (row.activeSelf != i < drift.Entries) row.SetActive(i < drift.Entries);
                if (i >= drift.Entries) continue;
                DriftEntry e = drift.Ranking[i];
                if (names[i].text != e.name) { names[i].text = e.name; dots[i].color = e.colour; }
                rows[i].color = new Color(1f, 1f, 1f, e.isPlayer ? 0.2f : 0.05f);
                scores[i].SetText("{0}", e.score);
            }
        }

        void TickCountdown(DriftState state, float dt)
        {
            if (state == DriftState.Countdown)
            {
                int now = Mathf.CeilToInt(drift.Countdown);
                if (now != shownCount) countdown.SetText("{0}", shownCount = now);
                countdown.gameObject.SetActive(true);
                goLeft = 0f;
                return;
            }
            if (state == DriftState.Waiting)
            {
                countdown.gameObject.SetActive(false);
                return;
            }
            if (shownCount > 0 && state == DriftState.Running)
            {
                shownCount = -1;
                goLeft = 0.8f;
                countdown.SetText("GO");
                return;
            }
            if (goLeft > 0f) goLeft -= dt;
            bool finished = state == DriftState.Finished;
            if (finished) countdown.SetText(drift.ReachedFinish ? "FINISH" : "TIME UP");
            bool show = finished || goLeft > 0f && state != DriftState.Idle;
            if (countdown.gameObject.activeSelf != show) countdown.gameObject.SetActive(show);
        }
    }
}
