using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Redline.Events
{
    /// <summary>The player's choices, kept in the progress file.</summary>
    [Serializable]
    public class GameSettings
    {
        public float masterVolume = 1f;
        public bool motionBlur = true;
        public bool cameraShake = true;
        public bool fullScreen = true;
        public bool mph;
        public int timeOfDay;      // Redline.World.TimeOfDay: 0 day, 1 sunset, 2 night
        // A new name, so that every earlier save starts at Medium, the default.
        public int quality;        // Redline.World.GraphicsLevel: 0 medium, 1 high
        public bool cap60 = true;  // at most 60 frames a second: less heat on a fanless Mac
    }

    /// <summary>How speeds are shown. Records are always stored in km/h.</summary>
    public static class Units
    {
        public static bool Mph;
        public static string SpeedUnit => Mph ? "mph" : "km/h";
        public static float Convert(float kmh) => Mph ? kmh * 0.621371f : kmh;
        public static string Speed(float kmh) => $"{Convert(kmh):F0} {SpeedUnit}";
    }

    /// <summary>Personal bests, stars and medals in a versioned JSON file. A bad file never stops the game.</summary>
    public class SaveData
    {
        public const int Version = 3;   // 2 adds race results, 3 drift event and police results; older files load unchanged
        public const string FileName = "redline_records.json";

        [Serializable]
        public class Record
        {
            public string id;
            public float best;
            public int stars;      // traps and drift zones: 0-3; sprints: medal, 1 bronze to 3 gold
            public float[] splits; // sprints: time at each checkpoint of the best run
        }

        /// <summary>Best race result for one route, mode and difficulty.</summary>
        [Serializable]
        public class RaceRecord
        {
            public string id;
            public int position;
            public float time;     // finish time, or how long the player lasted in an elimination
        }

        [Serializable]
        class Contents
        {
            public int version;
            public List<Record> records = new List<Record>();
            public GameSettings settings = new GameSettings();
            public List<RaceRecord> races = new List<RaceRecord>();
        }

        Contents contents = new Contents { version = Version };

        public string Path { get; }
        /// <summary>True if a damaged file was found; it was copied aside before being replaced.</summary>
        public bool WasDamaged { get; private set; }

        public SaveData(string path)
        {
            Path = path;
            Load();
        }

        public static string DefaultPath
        {
            get
            {
                string[] args = Environment.GetCommandLineArgs();
                int i = Array.IndexOf(args, "-redlineSave");   // development checks write elsewhere
                return Debug.isDebugBuild && i >= 0 && i + 1 < args.Length
                    ? args[i + 1] : System.IO.Path.Combine(Application.persistentDataPath, FileName);
            }
        }

        void Load()
        {
            try
            {
                if (!File.Exists(Path)) return;
                var read = JsonUtility.FromJson<Contents>(File.ReadAllText(Path));
                if (read == null || read.version < 1 || read.version > Version || read.records == null)
                    throw new InvalidDataException("unknown version or no records");
                contents = read;
                contents.version = Version;
            }
            catch (Exception e)
            {
                WasDamaged = true;
                Debug.LogWarning($"[Save] {Path} could not be read ({e.Message}); starting fresh.");
                try { File.Copy(Path, Path + ".damaged", true); }
                catch (Exception copy) { Debug.LogWarning("[Save] no backup: " + copy.Message); }
            }
        }

        public GameSettings Settings => contents.settings ?? (contents.settings = new GameSettings());

        /// <summary>Writes the file after a setting has changed.</summary>
        public void Save() => Write();

        /// <summary>Erases every result; the settings stay.</summary>
        public void ResetProgress()
        {
            contents.records.Clear();
            contents.races?.Clear();
            Write();
        }

        public RaceRecord GetRace(string id) => contents.races?.Find(r => r.id == id);

        /// <summary>Keeps the better place, then the shorter time. True if this is the new best.</summary>
        public bool SubmitRace(string id, int position, float time)
        {
            if (contents.races == null) contents.races = new List<RaceRecord>();
            RaceRecord record = GetRace(id);
            if (record != null && (position > record.position || (position == record.position && time >= record.time))) return false;
            if (record == null) contents.races.Add(record = new RaceRecord { id = id });
            record.position = position;
            record.time = time;
            Write();
            return true;
        }

        public Record Get(string id) => contents.records.Find(r => r.id == id);

        /// <summary>Stores a result and returns true if it beat the previous best (or was the first).</summary>
        public bool Submit(string id, float value, int stars, bool lowerIsBetter, float[] splits = null)
        {
            Record record = Get(id);
            bool better = record == null || (lowerIsBetter ? value < record.best : value > record.best);
            if (record == null) contents.records.Add(record = new Record { id = id });
            if (better)
            {
                record.best = value;
                record.splits = splits;
            }
            bool moreStars = stars > record.stars;
            if (moreStars) record.stars = stars;
            if (better || moreStars) Write();
            return better;
        }

        void Write()
        {
            try
            {
                string temporary = Path + ".tmp";
                File.WriteAllText(temporary, JsonUtility.ToJson(contents, true));
                if (File.Exists(Path)) File.Replace(temporary, Path, null);
                else File.Move(temporary, Path);
            }
            catch (Exception e) { Debug.LogWarning("[Save] not written: " + e.Message); }
        }
    }
}
