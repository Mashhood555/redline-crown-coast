using System.Collections.Generic;
using UnityEngine;

namespace Redline.Racing
{
    /// <summary>
    /// The trained drift drivers of one route: one set of genes per rival style (in DriverStyle order), and how
    /// the difficulties tone them down. Written by REDLINE/Train Drift Rivals.
    /// </summary>
    [CreateAssetMenu(menuName = "REDLINE/Drift Driver Data")]
    public class DriftDriverData : ScriptableObject
    {
        [System.Serializable]
        public class Style
        {
            public string rival;
            public bool trained;
            public float[] genes;
        }

        public Style[] styles = new Style[0];

        [Header("Easy, Normal, Hard")]
        public float[] speedScale = { 0.9f, 0.96f, 1f };
        public float[] angleScale = { 0.9f, 0.97f, 1f };
        public float[] throttleScale = { 0.9f, 0.96f, 1f };

        /// <summary>The genes of a rival, or the untrained driver if none were trained for these corners.</summary>
        public float[] Genes(int rival, IReadOnlyList<DriftCorner> corners, out bool trained)
        {
            trained = rival < styles.Length && styles[rival].trained
                      && styles[rival].genes.Length == DriftGenes.Length(corners.Count);
            return trained ? styles[rival].genes : DriftGenes.Untrained(corners);
        }

        public void Apply(DriftDriver driver, Difficulty difficulty)
        {
            int d = (int)difficulty;
            driver.SpeedScale = speedScale[d];
            driver.AngleScale = angleScale[d];
            driver.ThrottleScale = throttleScale[d];
        }
    }
}
