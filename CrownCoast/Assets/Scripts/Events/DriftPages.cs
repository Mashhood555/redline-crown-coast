using Redline.Events;
using Redline.Racing;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Redline.UI
{
    /// <summary>The Drift page and the drift result page of the menu.</summary>
    public partial class GameMenu
    {
        [SerializeField] DriftEventManager drift;

        int driftRoute;
        DriftKind driftKind;
        int driftRival;
        Difficulty driftDifficulty = Difficulty.Normal;
        Texture2D[] driftMaps;

        public void StartDrift(int route, DriftKind kind, Difficulty difficulty, int rival = 0)
        {
            EndActivities();
            drift.Begin(route, kind, difficulty, rival);
            Close();
        }

        void RestartDrift()
        {
            drift.Restart();
            Close();
        }

        void QuitDrift()
        {
            drift.Quit();
            Close();
        }

        void ShowDriftResult() => Open(MenuPage.DriftResult);

        void DriftPage()
        {
            RectTransform panel = Panel("DRIFT", 1280f, 900f);
            DriftEventData data = drift.Events[driftRoute];

            if (driftMaps == null) driftMaps = new Texture2D[drift.Events.Count];
            if (driftMaps[driftRoute] == null) driftMaps[driftRoute] = RouteMap(events.Map, data.route);
            var map = UiKit.Centre("Map", panel, 300f, -10f, 600f, 600f).gameObject.AddComponent<RawImage>();
            map.texture = driftMaps[driftRoute];
            map.raycastTarget = false;

            bool tandem = driftKind == DriftKind.Tandem;
            Choice(panel, 0, 240f, "Event", tandem ? "Tandem Drift" : "Drift Battle",
                () => driftKind = tandem ? DriftKind.Battle : DriftKind.Tandem, MenuPage.Drift);
            Choice(panel, 1, 150f, "Route", data.title, () => driftRoute = (driftRoute + 1) % drift.Events.Count, MenuPage.Drift);
            Choice(panel, 2, 60f, "Rivals", driftDifficulty.ToString(),
                () => driftDifficulty = (Difficulty)(((int)driftDifficulty + 1) % 3), MenuPage.Drift);
            if (tandem)
                Choice(panel, 3, -30f, "Partner", DriverStyle.All[driftRival].name,
                    () => driftRival = (driftRival + 1) % DriverStyle.All.Length, MenuPage.Drift);

            string goal = tandem
                ? $"1 star {data.stars[0]:F0}  ·  2 stars {data.stars[1]:F0}  ·  3 stars {data.stars[2]:F0}"
                : "out-drift 5 rivals on the road";
            UiKit.Text(UiKit.Centre("Goal", panel, -320f, tandem ? -100f : -30f, 580f, 36f), font, 22f, UiKit.White).text = goal;
            SaveData.Record best = events.Records.Get(DriftEventManager.RecordId(data, driftKind, driftDifficulty));
            UiKit.Text(UiKit.Centre("BestLabel", panel, -320f, -148f, 520f, 30f), font, 22f, UiKit.Red).text = "BEST RESULT";
            UiKit.Text(UiKit.Centre("Best", panel, -320f, -188f, 520f, 44f), font, 34f, UiKit.White).text =
                best == null ? "-" : $"{best.best:F0} pts";
            Stars(panel, -320f, -232f, best != null ? best.stars : 0, 36f);

            Button(panel, "Start", -320f, -310f, 420f, 76f, () => StartDrift(driftRoute, driftKind, driftDifficulty, driftRival));
            BackButton(panel);
        }

        static void Stars(RectTransform panel, float x, float y, int stars, float size)
        {
            for (int i = 0; i < 3; i++)
                UiKit.Image(UiKit.Centre("Star", panel, x + (i - 1) * size * 1.2f, y, size, size), UiKit.Star,
                    i < stars ? UiKit.Medals[3] : UiKit.Dim);
        }

        void DriftResultPage()
        {
            RectTransform panel = Panel(drift.Data.title.ToUpperInvariant(), 900f, 900f);
            bool battle = drift.Kind == DriftKind.Battle;
            UiKit.Text(UiKit.Centre("Mode", panel, 0f, 312f, 800f, 30f), font, 22f, UiKit.Red).text =
                ((battle ? "DRIFT BATTLE" : "TANDEM DRIFT") + "  ·  " + drift.Difficulty).ToUpperInvariant();
            UiKit.Text(UiKit.Centre("Points", panel, 0f, 246f, 800f, 70f), font, 62f, UiKit.White).text =
                battle ? $"{Ordinal(drift.Position)}  ·  {drift.Total:F0} pts" : $"{drift.Total:F0} pts";
            UiKit.Text(UiKit.Centre("Note", panel, 0f, 186f, 800f, 30f), font, 22f, UiKit.White).text =
                (drift.ReachedFinish ? "Finished in " + EventManager.FormatTime(drift.RunTime) : "Time ran out")
                + (drift.NewRecord ? "  ·  NEW BEST" : "");
            if (!battle) Stars(panel, 0f, 90f, drift.Stars, 90f);
            UiKit.Text(UiKit.Centre("Heading", panel, 0f, battle ? 140f : -10f, 800f, 30f), font, 22f, UiKit.Red).text = "RESULTS";
            {
                float top = battle ? 90f : -60f;
                for (int i = 0; i < drift.Entries; i++)
                {
                    DriftEntry e = drift.Ranking[i];
                    RectTransform row = UiKit.Centre("Row" + i, panel, 0f, top - i * 58f, 780f, 50f);
                    UiKit.Image(row, UiKit.Rounded, new Color(1f, 1f, 1f, e.isPlayer ? 0.18f : 0.05f));
                    UiKit.Text(UiKit.Centre("Place", row, -345f, 0f, 70f, 36f), font, 26f, UiKit.White).text = (i + 1).ToString();
                    UiKit.Image(UiKit.Centre("Dot", row, -280f, 0f, 22f, 22f), UiKit.Disc, e.colour);
                    UiKit.Text(UiKit.Centre("Name", row, -110f, 0f, 290f, 36f), font, 26f, UiKit.White, TextAlignmentOptions.Left).text = e.name;
                    UiKit.Text(UiKit.Centre("Score", row, 250f, 0f, 240f, 36f), font, 26f, UiKit.White, TextAlignmentOptions.Right).text =
                        $"{e.score:F0} pts";
                }
            }
            Button(panel, "Retry", -170f, -360f, 300f, 66f, RestartDrift);
            Button(panel, "Continue", 170f, -360f, 300f, 66f, QuitDrift);
        }
    }
}
