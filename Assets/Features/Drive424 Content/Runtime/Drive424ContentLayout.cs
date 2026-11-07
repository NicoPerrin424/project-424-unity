using System;
using UnityEngine;

namespace Perrinn.Drive424
{
    [CreateAssetMenu(fileName = "Nordschleife Content Layout", menuName = "PERRINN/Drive 424/Content Layout")]
    public sealed class Drive424ContentLayout : ScriptableObject
    {
        public int layoutVersion = 1;
        public string carId = "424";
        public string trackId = "nordschleife";
        public UnityEngine.Object scene;
        public ContentGroup[] groups;

        [Serializable]
        public sealed class ContentGroup
        {
            public string owner;
            public UnityEngine.Object[] assets;
        }
    }
}
