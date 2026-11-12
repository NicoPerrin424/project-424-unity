using UnityEngine;

namespace Perrinn424
{
    internal static class Drive424SteeringSettings
    {
        const string FeedbackKey = "Drive424.SteeringTests.UnityFeedback";
        internal static bool UnityFeedback => PlayerPrefs.GetInt(FeedbackKey, 0) == 1;
        internal static int Revision { get; private set; }

        internal static void Save(bool unityFeedback)
        {
            PlayerPrefs.SetInt(FeedbackKey, unityFeedback ? 1 : 0);
            PlayerPrefs.Save();
            ++Revision;
        }
    }
}
