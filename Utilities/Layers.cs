using System.Collections.Generic;
using GorillaLocomotion;
using UnityEngine;

namespace MonkeRip
{
    public static class Layers
    {
        static int debris = -1;

        // Hits the map but not the player's own colliders, is not climbable, and the main camera draws it.
        public static int Debris
        {
            get
            {
                if (debris >= 0) return debris;
                int walk = GTPlayer.hasInstance ? GTPlayer.Instance.locomotionEnabledLayers.value : 1;
                var playerLayers = new HashSet<int>();
                if (GTPlayer.hasInstance) foreach (var c in GTPlayer.Instance.GetComponentsInChildren<Collider>(true)) playerLayers.Add(c.gameObject.layer);
                Camera cam = Camera.main;
                int best = 0, bestScore = int.MinValue;
                for (int l = 0; l < 32; l++)
                {
                    if ((walk & (1 << l)) != 0) continue;
                    if (cam != null && (cam.cullingMask & (1 << l)) == 0) continue;
                    int score = 0;
                    for (int w = 0; w < 32; w++) if ((walk & (1 << w)) != 0) score += Physics.GetIgnoreLayerCollision(l, w) ? -10 : 4;
                    foreach (int p in playerLayers) score += Physics.GetIgnoreLayerCollision(l, p) ? 3 : -3;
                    if (string.IsNullOrEmpty(LayerMask.LayerToName(l))) score -= 1;
                    if (score > bestScore) { bestScore = score; best = l; }
                }
                debris = best;
                LogManager.Info("debris layer " + debris + " '" + LayerMask.LayerToName(debris) + "'");
                return debris;
            }
        }
    }
}
