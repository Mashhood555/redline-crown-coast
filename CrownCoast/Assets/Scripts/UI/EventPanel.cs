using Redline.Events;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Redline.UI
{
    /// <summary>Top centre: the running event, the start prompt, and the result card that hides by itself.</summary>
    public class EventPanel
    {
        const float CardSeconds = 5f;
        readonly EventManager events;
        readonly GameObject panel, card, prompt;
        readonly Vector3[] corners = new Vector3[4];
        readonly TextMeshProUGUI title, big, line, hint, cardTitle, cardValue, cardNote, promptText, countdown;
        readonly Image[] stars = new Image[3];
        float cardLeft, goLeft;
        Sprint offered;
        DriftZone zone;
        Sprint sprint;
        int count = -1;

        public bool CardVisible => card.activeSelf;
        public bool PanelVisible => panel.activeSelf;
        public string BigText => big.GetParsedText();

        public EventPanel(Transform parent, TMP_FontAsset font, EventManager events)
        {
            this.events = events;
            Vector2 top = new Vector2(0.5f, 1f);

            RectTransform p = UiKit.Rect("EventPanel", parent, top, new Vector2(0f, -28f), new Vector2(520f, 150f));
            UiKit.Image(p, UiKit.Rounded, UiKit.Panel);
            title = UiKit.Text(UiKit.Centre("Title", p, 0f, 52f, 500f, 30f), font, 22f, UiKit.Red);
            big = UiKit.Text(UiKit.Centre("Value", p, 0f, 8f, 500f, 62f), font, 54f, UiKit.White);
            line = UiKit.Text(UiKit.Centre("Line", p, 0f, -34f, 500f, 30f), font, 24f, UiKit.White);
            hint = UiKit.Text(UiKit.Centre("Hint", p, 0f, -60f, 500f, 22f), font, 15f, new Color(1f, 1f, 1f, 0.6f));
            panel = p.gameObject;

            RectTransform c = UiKit.Rect("ResultCard", parent, top, new Vector2(0f, -200f), new Vector2(520f, 220f));
            UiKit.Image(c, UiKit.Rounded, UiKit.Panel);
            cardTitle = UiKit.Text(UiKit.Centre("Title", c, 0f, 78f, 500f, 32f), font, 24f, UiKit.Red);
            cardValue = UiKit.Text(UiKit.Centre("Value", c, 0f, 30f, 500f, 64f), font, 56f, UiKit.White);
            for (int i = 0; i < 3; i++)
                stars[i] = UiKit.Image(UiKit.Centre("Star", c, (i - 1) * 70f, -34f, 60f, 60f), UiKit.Star, UiKit.Dim);
            cardNote = UiKit.Text(UiKit.Centre("Note", c, 0f, -84f, 500f, 30f), font, 24f, UiKit.White);
            card = c.gameObject;

            RectTransform q = UiKit.Rect("Prompt", parent, new Vector2(0.5f, 0f), new Vector2(0f, 200f), new Vector2(620f, 60f));
            UiKit.Image(q, UiKit.Rounded, UiKit.Panel);
            promptText = UiKit.Text(UiKit.Centre("Text", q, 0f, 0f, 600f, 50f), font, 28f, UiKit.White);
            prompt = q.gameObject;

            countdown = UiKit.Text(UiKit.Centre("Countdown", parent, 0f, 120f, 500f, 220f), font, 180f, UiKit.White);
            countdown.outlineWidth = 0.2f;
            countdown.outlineColor = new Color32(20, 20, 20, 255);
            countdown.gameObject.SetActive(false);

            panel.SetActive(false);
            card.SetActive(false);
            prompt.SetActive(false);
        }

        /// <summary>The screen area (pixels) of the result card or event panel, empty if neither is up.</summary>
        public Rect Covered
        {
            get
            {
                GameObject shown = card.activeSelf ? card : panel.activeSelf ? panel : null;
                if (shown == null) return default;
                ((RectTransform)shown.transform).GetWorldCorners(corners);   // an overlay canvas: world = screen
                return UnityEngine.Rect.MinMaxRect(corners[0].x, corners[0].y, corners[2].x, corners[2].y);
            }
        }

        public void Show(EventResult result)
        {
            cardTitle.text = result.title.ToUpperInvariant();
            cardValue.text = result.value;
            for (int i = 0; i < 3; i++)
            {
                // A sprint shows one star in its medal's colour.
                stars[i].gameObject.SetActive(!result.isSprint || i == 1);
                stars[i].color = result.isSprint ? UiKit.Medals[result.stars]
                    : i < result.stars ? UiKit.Medals[3] : UiKit.Dim;
            }
            string medal = !result.isSprint ? "" : result.stars == 3 ? "GOLD MEDAL" : result.stars == 2 ? "SILVER MEDAL"
                : result.stars == 1 ? "BRONZE MEDAL" : "NO MEDAL";
            cardNote.text = result.newRecord ? (medal.Length > 0 ? medal + "  ·  NEW RECORD" : "NEW RECORD") : medal;
            card.SetActive(true);
            cardLeft = CardSeconds;
        }

        public void Tick(float dt)
        {
            if (cardLeft > 0f && (cardLeft -= dt) <= 0f) card.SetActive(false);

            if (events.Offered != offered)
            {
                offered = events.Offered;
                prompt.SetActive(offered != null);
                if (offered != null)
                {
                    SaveData.Record best = events.Records.Get(offered.data.id);
                    promptText.text = $"<color=#EE292E>E</color>  Start {offered.data.title}"
                        + (best != null ? $"   ·   best {EventManager.FormatTime(best.best)}" : "");
                }
            }

            TickCountdown(dt);

            if (events.ActiveSprint != null) TickSprint();
            else if (events.ActiveZone != null) TickDrift();
            else
            {
                zone = null;
                sprint = null;
                if (panel.activeSelf) panel.SetActive(false);
            }
        }

        void TickCountdown(float dt)
        {
            if (events.State == SprintState.Countdown)
            {
                int now = Mathf.CeilToInt(events.Countdown);
                if (now != count) countdown.SetText("{0}", count = now);
                countdown.gameObject.SetActive(true);
                goLeft = 0f;
            }
            else if (count > 0)
            {
                count = 0;
                goLeft = events.State == SprintState.Running ? 0.8f : 0f;
                countdown.SetText("GO");
                countdown.gameObject.SetActive(goLeft > 0f);
            }
            else if (goLeft > 0f && (goLeft -= dt) <= 0f) countdown.gameObject.SetActive(false);
        }

        void TickDrift()
        {
            if (zone != events.ActiveZone)
            {
                zone = events.ActiveZone;
                sprint = null;
                title.text = zone.data.title.ToUpperInvariant() + "  ·  DRIFT";
                hint.SetText("");
                panel.SetActive(true);
            }
            DriftScorer s = events.Scorer;
            big.SetText("{0}", Mathf.RoundToInt(s.Banked + s.Current));
            line.SetText("x{0:1}   drift {1}", s.Multiplier, Mathf.RoundToInt(s.Current));
        }

        void TickSprint()
        {
            if (sprint != events.ActiveSprint)
            {
                sprint = events.ActiveSprint;
                zone = null;
                title.text = sprint.data.title.ToUpperInvariant();
                hint.text = "Backspace: restart   ·   hold: quit";
                panel.SetActive(true);
            }
            int hundredths = Mathf.RoundToInt(events.RaceTime * 100f);
            big.SetText("{0}:{1:00}.{2:00}", hundredths / 6000, hundredths / 100 % 60, hundredths % 100);
            float next = events.NextCheckpoint, total = sprint.checkpoints.Length;
            if (events.Missed) line.SetText("<color=#EE292E>CHECKPOINT MISSED - GO BACK</color>");
            else if (float.IsNaN(events.Split)) line.SetText("checkpoint {0}/{1}", next, total);
            else if (events.Split <= 0f) line.SetText("checkpoint {0}/{1}   <color=#4BE37A>-{2:2}</color>", next, total, -events.Split);
            else line.SetText("checkpoint {0}/{1}   <color=#FF6A5C>+{2:2}</color>", next, total, events.Split);
        }
    }
}
