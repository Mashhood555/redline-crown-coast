using Redline.Vehicle;
using Redline.Events;
using UnityEngine;

namespace Redline.UI
{
    /// <summary>Short interface sounds, at the same master volume as the car.</summary>
    [RequireComponent(typeof(AudioSource))]
    public class UiSounds : MonoBehaviour
    {
        [SerializeField] VehicleAudioConfig volumeSource;
        [Tooltip("In the order of the Cue enum: countdown, go, checkpoint, star, record.")]
        [SerializeField] AudioClip[] clips;
        [SerializeField, Range(0f, 1f)] float level = 0.6f;

        AudioSource source;

        void Awake()
        {
            source = GetComponent<AudioSource>();
            source.spatialBlend = 0f;
            source.playOnAwake = false;
            source.ignoreListenerPause = true;
        }

        public void Play(Cue cue)
        {
            int i = (int)cue;
            if (i < clips.Length && clips[i] != null) source.PlayOneShot(clips[i], level * volumeSource.masterVolume);
        }
    }
}
