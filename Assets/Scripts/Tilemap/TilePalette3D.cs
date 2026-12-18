using System.Collections.Generic;
using UnityEngine;

namespace GolfD.Tilemap
{
    /// <summary>
    /// Asset containing the Prefabs available to the Tilemap 3D painting tool.
    /// </summary>
    [CreateAssetMenu(
        fileName = "TilePalette3D",
        menuName = "Minigolf/Tile Palette 3D"
    )]
    public class TilePalette3D : ScriptableObject
    {
        [SerializeField]
        private List<GameObject> prefabs = new List<GameObject>();

        public List<GameObject> Prefabs => prefabs;
    }
}
