using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace EmeraudeCoffres
{
    // Le jeu laisse ouvrir un coffre dont la surface est à moins de 5 m des yeux (Player.m_maxInteractDistance),
    // puis referme son panneau dès que le pied du coffre est à plus de 4 m des pieds du joueur
    // (InventoryGui.m_autoCloseDistance). Un coffre empilé en hauteur, ou ouvert d'un peu loin, s'ouvre donc
    // (bruit et couvercle) et son panneau se referme à l'image suivante. Le panneau reste ouvert jusqu'à
    // Chests.CloseDistance (8 m, comme BuildOnShip sur un bateau), et au-delà tant que la surface du coffre reste
    // à portée d'interaction.
    //
    // Le panneau se cache aussi tant que le joueur n'est pas propriétaire réseau du coffre : on le note dans le
    // journal pour savoir si ce cas arrive.
    [HarmonyPatch(typeof(InventoryGui), "UpdateContainer")]
    static class AutoClosePatch
    {
        static Container waiting;   // coffre ouvert dont on attend la propriété
        static float waitingSince;
        static ConfigEntry<float> closeDistance;

        internal static void Bind(ConfigFile config)
        {
            closeDistance = config.Bind("Chests", "CloseDistance", 8f,
                new ConfigDescription("Distance in meters between you and a chest's base at which its panel closes. " +
                    "The base game uses 4. / Distance en mètres entre toi et le pied d'un coffre à laquelle son panneau " +
                    "se referme. Le jeu de base utilise 4.",
                    new AcceptableValueRange<float>(4f, 20f)));
        }

        [HarmonyPriority(Priority.Low)]   // après BuildOnShip, qui remet la distance à 4 m (8 m sur un bateau) à chaque image
        static void Prefix(InventoryGui __instance, Player player, Container ___m_currentContainer,
            out float __state)
        {
            __state = __instance.m_autoCloseDistance;
            var container = ___m_currentContainer;
            if (waiting != null && waiting != container)
            {
                Plugin.Log.LogInfo($"Chest panel closed before this player owned {waiting.name} ({Time.time - waitingSince:0.0} s)");
                waiting = null;
            }
            if (container == null || player == null || !InventoryGui.IsVisible()) return;

            if (!container.IsOwner())
            {
                if (waiting != container)
                {
                    waiting = container;
                    waitingSince = Time.time;
                    long owner = container.GetComponent<ZNetView>()?.GetZDO()?.GetOwner() ?? 0L;
                    Plugin.Log.LogInfo($"Chest panel hidden: {container.name} is owned by {owner}, not by this player ({ZDOMan.GetSessionID()})");
                }
                return;
            }
            if (waiting == container)
            {
                Plugin.Log.LogInfo($"Chest panel shown: this player owns {container.name} after {Time.time - waitingSince:0.0} s");
                waiting = null;
            }

            float limit = Mathf.Max(__state, closeDistance.Value);
            __instance.m_autoCloseDistance = limit;
            float feet = Vector3.Distance(container.transform.position, player.transform.position);
            if (feet <= limit) return;
            float surface = SurfaceDistance(container, player.m_eye.position);
            if (surface <= player.m_maxInteractDistance)
                __instance.m_autoCloseDistance = feet + 0.01f;
            else
                Plugin.Log.LogInfo($"Chest panel closed: {container.name} is out of reach ({surface:0.0} m from its surface, {feet:0.0} m from its base)");
        }

        // La distance n'est changée que le temps de cet appel.
        static void Postfix(InventoryGui __instance, float __state) => __instance.m_autoCloseDistance = __state;

        // Distance des yeux au point le plus proche du coffre (boîtes englobantes de ses collisions).
        static float SurfaceDistance(Container container, Vector3 eye)
        {
            float best = float.PositiveInfinity;
            foreach (var collider in container.GetComponentsInChildren<Collider>())
            {
                if (!collider.enabled || collider.isTrigger) continue;
                best = Mathf.Min(best, Vector3.Distance(collider.bounds.ClosestPoint(eye), eye));
            }
            return best;
        }
    }
}
