#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Redline.Racing;
using Redline.UI;
using UnityEditor;
using UnityEngine;

namespace Redline.Events
{
    public partial class ActivityTestRunner
    {
        static readonly float[] AutoCruise = { 22f, 20f }, AutoCorner = { 35f, 15f }, AutoFloor = { 17f, 0f };

        IEnumerator DriftTests()
        {
            DriftEventData mountain = drift.Events[1];
            DriftZone serpentine = events.Zones.First(z => z.data.id == "drift_serpentine");
            float a = mountain.route.NearestAnywhere(serpentine.startGate.transform.position, out float offA);
            float b = mountain.route.NearestAnywhere(serpentine.endGate.transform.position, out float offB);
            Result("Mountain Descent contains the Serpentine", "both gates on the route, in order",
                $"gates at {F(a, 0)} and {F(b, 0)} of {F(mountain.route.lapLength, 0)} m, {F(Mathf.Abs(offA))} / {F(Mathf.Abs(offB))} m off",
                Mathf.Abs(offA) < 3f && Mathf.Abs(offB) < 3f && a > mountain.route.startS && b > a
                && b < mountain.route.startS + mountain.route.lapLength);

            for (int route = 0; route < 2; route++)
                foreach (DriftKind kind in new[] { DriftKind.Run, DriftKind.Battle })
                    yield return DriftEvent(route, kind);
            yield return DriftRulesAndControls();
        }

        IEnumerator DriftEvent(int route, DriftKind kind)
        {
            events.UseRecords(TempSave("activity"));
            bool ready = false;
            void Ready() => ready = true;
            drift.ResultReady += Ready;
            menu.StartDrift(route, kind, Difficulty.Normal);
            string title = $"{drift.Data.title} {kind}";
            Vector3 grid = car.Body.position;
            float countdown = 0f;
            while (drift.State == DriftState.Countdown && countdown < 2.5f) { yield return step; countdown += Time.fixedDeltaTime; }
            float held = Vector3.Distance(grid, car.Body.position);

            int ticks = 0, unsorted = 0, hudMissing = 0, timerWrong = 0;
            float midRival = -1f, lastLeft = float.MaxValue;
            stuckResets = 0;
            yield return DriftDrive(AutoCruise[route], AutoCorner[route], AutoFloor[route], () =>
            {
                if (drift.TimeLeft > lastLeft + 0.001f) timerWrong++;
                lastLeft = drift.TimeLeft;
                for (int i = 1; i < drift.Entries; i++)
                    if (drift.Ranking[i - 1].score < drift.Ranking[i].score) unsorted++;
                if (++ticks % 50 == 0 && (!hud.Drift.Visible || hud.Drift.RankingVisible != (kind == DriftKind.Battle))) hudMissing++;
                if (midRival < 0f && drift.RunTime > drift.Data.referenceTime * 0.5f && kind == DriftKind.Battle)
                    midRival = drift.Ranking.First(e => !e.isPlayer).score;
            });
            float total = drift.Total, time = drift.RunTime;
            Result($"{title}: countdown", "car held", $"moved {F(held, 2)} m", held < 0.3f);
            Result($"{title}: scores and reaches the finish", "points > 0, finish before the time limit",
                $"{F(total, 0)} pts, {T(time)} of {F(drift.Data.timeLimit, 0)} s, finish {drift.ReachedFinish}, stuck resets {stuckResets}",
                total > 0f && drift.ReachedFinish);
            Result($"{title}: timer and HUD", "counts down, HUD shown", $"timer errors {timerWrong}, HUD missing {hudMissing}",
                timerWrong == 0 && hudMissing == 0);
            if (kind == DriftKind.Battle)
            {
                string[] names = drift.Ranking.Select(e => e.name).OrderBy(n => n).ToArray();
                bool targets = drift.Ranking.All(e => e.isPlayer || e.score == e.target);
                float finalMid = drift.Ranking.First(e => !e.isPlayer).score;
                Result($"{title}: ranking", "you + 5 named rivals, sorted, scores build up to their targets",
                    $"{string.Join(", ", drift.Ranking.Select(e => $"{e.name} {e.score:F0}"))}; place {drift.Position}, unsorted {unsorted}, " +
                    $"a rival at half time {F(midRival, 0)}",
                    names.Distinct().Count() == 6 && unsorted == 0 && targets && midRival > 0f && midRival < finalMid * 1.3f);
            }
            for (float until = Time.realtimeSinceStartup + 20f; !ready && Time.realtimeSinceStartup < until;) yield return step;
            drift.ResultReady -= Ready;
            yield return null;
            Result($"{title}: result screen", "Retry and Continue", $"page {menu.Page}, {string.Join(", ", menu.Controls.Select(c => c.name))}",
                ready && menu.Page == MenuPage.DriftResult && menu.Controls.Count == 2);
            SaveData.Record record = new SaveData(events.Records.Path).Get(DriftEventManager.RecordId(drift.Data, kind, Difficulty.Normal));
            Result($"{title}: best saved", "same points and stars on reload",
                record == null ? "none" : $"{F(record.best, 0)} pts, {record.stars} stars",
                record != null && record.best == total && record.stars == drift.Stars);

            menu.Controls[0].GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
            yield return step;
            bool retried = drift.State == DriftState.Countdown && drift.Total == 0f && menu.Page == MenuPage.None;
            drift.Quit();
            yield return step;
            Result($"{title}: Retry, then quit", "countdown again, then free roam", $"retried {retried}, state {drift.State}, locked {input.Locked}",
                retried && drift.State == DriftState.Idle && !input.Locked && !events.Suspended && !input.OverrideActive);
        }

        IEnumerator DriftRulesAndControls()
        {
            DriftEventData city = drift.Events[0];
            float limit = city.timeLimit;
            city.timeLimit = 6f;
            menu.StartDrift(0, DriftKind.Run, Difficulty.Normal);
            while (drift.State == DriftState.Countdown) yield return step;
            input.SetOverride(1f, 0f, 0f, false);
            while (drift.State == DriftState.Running) yield return step;
            city.timeLimit = limit;
            Result("Drift: time limit ends the run", "finished at 6 s, not at the line",
                $"state {drift.State}, {F(drift.RunTime, 2)} s, finish {drift.ReachedFinish}",
                drift.State == DriftState.Finished && !drift.ReachedFinish && Mathf.Abs(drift.RunTime - 6f) < 0.1f);
            menu.StartDrift(1, DriftKind.Battle, Difficulty.Hard);
            while (drift.State == DriftState.Countdown) yield return step;
            yield return Steps(1f);

            menu.Open(MenuPage.Pause);
            yield return null;
            float time = drift.RunTime;
            yield return Real(1f);
            Result("Drift: pause", "timer stops, Restart and Quit offered", $"{F(time, 2)} -> {F(drift.RunTime, 2)} s",
                drift.RunTime == time && menu.Controls.Any(c => c.name == "Restart drift") && menu.Controls.Any(c => c.name == "Quit drift"));
            menu.Drive();

            float progress = drift.Progress;
            car.ResetVehicle();
            yield return Steps(0.5f);
            Result("Drift: reset", "run goes on, drift in hand lost", $"state {drift.State}, current {F(drift.Scorer.Current, 0)}",
                drift.State == DriftState.Running && drift.Scorer.Current < 1f);
            car.Teleport(new Vector3(car.Body.position.x, -4f, car.Body.position.z), Quaternion.identity);
            yield return Steps(1f);
            Result("Drift: fall", "back on the road, run goes on", $"height {F(car.Body.position.y)} m, state {drift.State}",
                car.Body.position.y > 0f && drift.State == DriftState.Running);

            drift.Restart();
            Result("Drift: restart", "countdown from the start", $"{drift.State}, time {F(drift.RunTime, 2)}",
                drift.State == DriftState.Countdown && drift.RunTime == 0f && drift.Total == 0f);
            menu.Open(MenuPage.Pause);
            menu.GoToStart();
            yield return step;
            Result("Drift: Go to start ends it", "free roam", $"state {drift.State}, suspended {events.Suspended}",
                drift.State == DriftState.Idle && !events.Suspended && !input.Locked && car.Body.constraints == RigidbodyConstraints.None);
        }

        IEnumerator DriftScreens()
        {
            PlayModeWindow.SetCustomRenderingResolution(1920, 1080, "Activity tests 1080p");
            events.UseRecords(TempSave("activity"));
            Time.timeScale = Fast;
            menu.StartDrift(1, DriftKind.Battle, Difficulty.Normal);     // the descent drifts far more
            bool shot = false;
            yield return DriftDrive(AutoCruise[1], AutoCorner[1], AutoFloor[1], () =>
            {
                if (!shot && drift.RunTime > 20f && drift.Scorer.Current > 60f)
                { shot = true; StartCoroutine(Shot("drift_battle.png")); }
            });
            if (!shot) Log("  drift_battle.png: no drift over 60 pts after 20 s");
            yield return Real(3f);
            yield return Shot("drift_result.png");
            drift.Quit();
            menu.Open(MenuPage.Main);
            yield return Real(1f);
            yield return Shot("new_menu.png");
            menu.Drive();
        }
    }
}
#endif
