using Redline.Police;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Redline.UI
{
    /// <summary>In a chase: heat level, time, and the escape and busted bars.</summary>
    public class ChaseHud
    {
        readonly PoliceManager police;
        readonly GameObject board, escape, busted;
        readonly Image[] heat = new Image[3];
        readonly RectTransform escapeFill, bustFill;
        readonly TextMeshProUGUI time, state;
        float refresh;

        public bool Visible => board.activeSelf;

        public ChaseHud(RectTransform safe, TMP_FontAsset font, PoliceManager police)
        {
            this.police = police;
            RectTransform b = UiKit.Rect("ChaseBoard", safe, new Vector2(0f, 1f), new Vector2(40f, -28f), new Vector2(330f, 160f));
            UiKit.Image(b, UiKit.Rounded, UiKit.Panel);
            UiKit.Text(UiKit.Centre("Label", b, -90f, 48f, 110f, 34f), font, 26f, UiKit.Red).text = "HEAT";
            for (int i = 0; i < 3; i++)
                heat[i] = UiKit.Image(UiKit.Centre("Heat" + i, b, 10f + i * 52f, 48f, 44f, 44f), UiKit.Star, UiKit.Dim);
            time = UiKit.Text(UiKit.Centre("Time", b, 0f, -4f, 300f, 40f), font, 36f, UiKit.White);
            state = UiKit.Text(UiKit.Centre("State", b, 0f, -48f, 300f, 30f), font, 22f, UiKit.White);
            board = b.gameObject;

            escape = Bar(safe, font, "EscapeBar", "ESCAPING", new Color(0.25f, 1f, 0.45f), -40f, out escapeFill);
            busted = Bar(safe, font, "BustBar", "BUSTED", UiKit.Red, -110f, out bustFill);
            board.SetActive(false);
        }

        static GameObject Bar(RectTransform safe, TMP_FontAsset font, string name, string label, Color colour, float y,
                              out RectTransform fill)
        {
            RectTransform root = UiKit.Rect(name, safe, new Vector2(0.5f, 1f), new Vector2(0f, y), new Vector2(560f, 60f));
            UiKit.Image(root, UiKit.Rounded, UiKit.Panel);
            UiKit.Text(UiKit.Centre("Label", root, 0f, 12f, 540f, 30f), font, 26f, colour).text = label;
            RectTransform track = UiKit.Centre("Track", root, 0f, -16f, 520f, 10f);
            UiKit.Image(track, null, UiKit.Dim);
            fill = UiKit.Rect("Fill", track, new Vector2(0f, 0.5f), Vector2.zero, new Vector2(0f, 10f));
            UiKit.Image(fill, null, colour);
            root.gameObject.SetActive(false);
            return root.gameObject;
        }

        public void Tick(float dt)
        {
            bool on = police.State != ChaseState.None;
            if (board.activeSelf != on) { board.SetActive(on); refresh = 0f; }
            bool chasing = police.State == ChaseState.Chasing;
            Show(escape, escapeFill, chasing ? police.EscapeProgress : 0f);
            Show(busted, bustFill, chasing ? police.BustProgress : 0f);
            if (!on || (refresh -= dt) > 0f) return;
            refresh = 0.1f;
            for (int i = 0; i < 3; i++) heat[i].color = i < police.Heat ? UiKit.Red : UiKit.Dim;
            int seconds = (int)police.ChaseTime;
            time.SetText("{0}:{1:00}", (float)(seconds / 60), (float)(seconds % 60));
            string text = chasing ? "POLICE CHASE" : police.Escaped ? "ESCAPED" : "BUSTED";
            if (state.text != text) state.text = text;
        }

        static void Show(GameObject bar, RectTransform fill, float progress)
        {
            if (bar.activeSelf != progress > 0.01f) bar.SetActive(progress > 0.01f);
            fill.sizeDelta = new Vector2(520f * Mathf.Clamp01(progress), 10f);
        }
    }
}
