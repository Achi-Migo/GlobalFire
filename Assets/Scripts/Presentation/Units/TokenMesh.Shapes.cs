using UnityEngine;

namespace GlobalFire.Presentation
{
    // LEAD PLACEHOLDER (V12 units agent pending): concrete silhouettes for the tabletop tokens.
    // Local +Y is up, +Z is the nose. Distinct profiles so the six unit types read at a glance.
    internal sealed partial class TokenMesh
    {
        void Headquarters()
        {
            Foot(30f, 26f);
            Block(Deep, 0f, 6f, 0f, 26f, 12f, 22f, cut: 3f, taper: 0.94f, bevel: 1.2f);   // main hall
            Block(Steel, 0f, 16f, -2f, 16f, 10f, 14f, cut: 2f, bevel: 1f);                  // upper deck
            Block(Team, 0f, 24f, -2f, 10f, 6f, 10f, bevel: 0.8f);                            // command cap
            Round(Gold, 0f, 30f, -2f, 1.4f, 8f, 1.4f, taper: 0.6f, sides: 6);                // antenna
            Block(Bone, 0f, 8f, 12f, 12f, 3f, 1.2f);                                         // intake face
        }

        void Outpost()
        {
            Foot(22f, 20f);
            Block(Deep, 0f, 4f, 0f, 20f, 8f, 18f, cut: 4f, taper: 0.82f, bevel: 1.6f);       // sloped bunker
            Block(Steel, 0f, 9f, 0f, 12f, 3f, 11f, bevel: 1f);                                // roof plate
            Block(Team, 0f, 6f, 9f, 8f, 2.4f, 1.4f);                                           // firing slit
        }

        void Hauler()
        {
            Foot(16f, 24f);
            Round(Rubber, -6f, 2.4f, 0f, 4f, 4f, 4f, sides: 8);                               // wheels L
            Round(Rubber, 6f, 2.4f, 0f, 4f, 4f, 4f, sides: 8);                                // wheels R
            Block(Olive, 0f, 6f, -3f, 14f, 7f, 14f, cut: 2f, bevel: 1f);                       // haul bed
            Block(Steel, 0f, 8f, 7f, 10f, 6f, 7f, bevel: 1.2f);                                 // cab
            Block(Team, 0f, 12f, 7f, 6f, 1.6f, 4f);                                             // beacon
            Round(Glass, 0f, 9f, 10f, 5f, 3f, 1f, sides: 6);                                    // window
        }

        void Armor()
        {
            Foot(16f, 26f);
            Block(Deep, 0f, 3.4f, 0f, 15f, 5f, 24f, cut: 3f, bevel: 1f);                        // tracks base
            Block(Olive, 0f, 7f, -1f, 12f, 5f, 18f, cut: 2f, bevel: 1.2f);                       // hull
            Round(Steel, 0f, 11f, 1f, 9f, 5f, 10f, sides: 10);                                   // turret
            Round(Steel, 0f, 11f, 12f, 2.2f, 2.2f, 12f, taper: 0.85f, sides: 8, pitch: 90f);     // barrel
            Block(Team, 0f, 13f, 1f, 5f, 1.4f, 5f);                                              // hatch mark
        }

        void Scout(bool sniper)
        {
            Foot(8f, 8f);
            Round(Olive, 0f, 5f, 0f, 6f, 8f, 5f, taper: 0.7f, sides: 8);                         // body
            Round(Skin, 0f, 11f, 0f, 4f, 4f, 4f, sides: 8);                                      // head
            Block(Team, 0f, 8f, 2f, 5f, 1.6f, 3f);                                               // collar
            if (sniper)
            {
                Round(Steel, 0f, 9f, 6f, 1.4f, 1.4f, 12f, taper: 0.8f, sides: 6, pitch: 90f);     // long barrel
            }
            else
            {
                Round(Steel, 0f, 9f, 4f, 1.6f, 1.6f, 7f, taper: 0.85f, sides: 6, pitch: 90f);     // carbine
            }
        }
    }
}
