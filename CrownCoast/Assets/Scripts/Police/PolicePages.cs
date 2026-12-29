using Redline.Events;
using Redline.Police;
using UnityEngine;

namespace Redline.UI
{
    /// <summary>The menu's Police Chase entry and the chase result page.</summary>
    public partial class GameMenu
    {
        [SerializeField] PoliceManager police;

        /// <summary>A chase starts where the car is.</summary>
        public void StartChase()
        {
            EndActivities();
            events.Abandon();
            Close();
            police.StartChase();
        }

        void QuitChase()
        {
            police.QuitChase();
            Close();
        }

        void ShowChaseResult() => Open(MenuPage.ChaseResult);

        void ChaseResultPage()
        {
            RectTransform panel = Panel("POLICE CHASE", 900f, 640f);
            UiKit.Text(UiKit.Centre("Outcome", panel, 0f, 140f, 800f, 80f), font, 72f, police.Escaped ? UiKit.White : UiKit.Red).text =
                police.Escaped ? "ESCAPED" : "BUSTED";
            UiKit.Text(UiKit.Centre("Time", panel, 0f, 50f, 800f, 36f), font, 30f, UiKit.White).text =
                $"Survived {EventManager.FormatTime(police.ChaseTime)}  ·  heat {police.Heat}";
            UiKit.Text(UiKit.Centre("Points", panel, 0f, -10f, 800f, 44f), font, 38f, UiKit.White).text = $"{police.Points} pts";
            SaveData.Record best = events.Records.Get(PoliceManager.RecordId);
            UiKit.Text(UiKit.Centre("Best", panel, 0f, -70f, 800f, 30f), font, 22f, UiKit.Red).text =
                police.NewRecord ? "NEW BEST CHASE" : best != null ? $"BEST CHASE  {best.best:F0} pts" : "";
            Button(panel, "Retry", -170f, -180f, 300f, 66f, StartChase);
            Button(panel, "Continue", 170f, -180f, 300f, 66f, QuitChase);
        }
    }
}
