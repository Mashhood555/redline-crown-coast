using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Redline.EditorTools
{
    /// <summary>Synthesises the interface sounds as small WAV files, in the order of the Cue enum.</summary>
    public static class UiSoundMaker
    {
        const int Rate = 44100;

        public static AudioClip[] Build(string folder) => new[]
        {
            Make(folder, "ui_countdown", 0.16f, 660f),
            Make(folder, "ui_go", 0.42f, 1320f),
            Make(folder, "ui_checkpoint", 0.11f, 880f, 1320f),
            Make(folder, "ui_star", 0.12f, 784f, 988f, 1175f),
            Make(folder, "ui_record", 0.13f, 784f, 988f, 1175f, 1568f),
        };

        static AudioClip Make(string folder, string name, float noteSeconds, params float[] notes)
        {
            int perNote = (int)(noteSeconds * Rate), samples = perNote * notes.Length;
            using (var writer = new BinaryWriter(File.Create($"{folder}/{name}.wav")))
            {
                writer.Write("RIFF".ToCharArray());
                writer.Write(36 + samples * 2);
                writer.Write("WAVEfmt ".ToCharArray());
                writer.Write(16);
                writer.Write((short)1);            // PCM
                writer.Write((short)1);            // mono
                writer.Write(Rate);
                writer.Write(Rate * 2);
                writer.Write((short)2);
                writer.Write((short)16);
                writer.Write("data".ToCharArray());
                writer.Write(samples * 2);
                for (int i = 0; i < samples; i++)
                {
                    int n = i / perNote;
                    float t = (i - n * perNote) / (float)Rate;
                    float envelope = Mathf.Min(1f, t / 0.005f) * Mathf.Clamp01((noteSeconds - t) / (noteSeconds * 0.6f));
                    float phase = 2f * Mathf.PI * notes[n] * t;
                    float wave = Mathf.Sin(phase) * 0.8f + Mathf.Sin(phase * 2f) * 0.2f;
                    writer.Write((short)(wave * envelope * 0.55f * short.MaxValue));
                }
            }
            string path = $"{folder}/{name}.wav";
            AssetDatabase.ImportAsset(path);
            return AssetDatabase.LoadAssetAtPath<AudioClip>(path);
        }
    }
}
