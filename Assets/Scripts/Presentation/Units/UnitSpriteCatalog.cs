using System;
using System.Collections.Generic;
using UnityEngine;

namespace GlobalFire.Presentation
{
    // Registry mapping unit DefId -> UnitSpriteDef. Supports Resources auto-load and runtime registration.
    [CreateAssetMenu(fileName = "UnitSpriteCatalog", menuName = "GlobalFire/HD2D/Unit Sprite Catalog")]
    public sealed class UnitSpriteCatalog : ScriptableObject
    {
        public const string DefaultResourcePath = "HD2D/UnitSpriteCatalog";

        [SerializeField] List<UnitSpriteDef> entries = new();

        readonly Dictionary<string, UnitSpriteDef> lookup = new(StringComparer.OrdinalIgnoreCase);
        bool dirty = true;

        public Color Player0TeamColor = new Color(0.16f, 0.52f, 0.98f, 1f);
        public Color Player1TeamColor = new Color(0.92f, 0.22f, 0.18f, 1f);
        public Color NeutralTeamColor = new Color(0.62f, 0.65f, 0.68f, 1f);

        public int Count
        {
            get
            {
                EnsureIndex();
                return lookup.Count;
            }
        }

        public bool TryGet(string defId, out UnitSpriteDef def)
        {
            if (string.IsNullOrEmpty(defId))
            {
                def = null;
                return false;
            }
            EnsureIndex();
            return lookup.TryGetValue(defId, out def) && def != null && def.IsValid;
        }

        public void Register(UnitSpriteDef def)
        {
            if (def == null || string.IsNullOrEmpty(def.DefId)) return;
            EnsureIndex();
            lookup[def.DefId] = def;
        }

        public Color ResolveTeamColor(int ownerId)
        {
            if (ownerId == 0) return Player0TeamColor;
            if (ownerId == 1) return Player1TeamColor;
            return NeutralTeamColor;
        }

        void OnEnable() => dirty = true;

        void EnsureIndex()
        {
            if (!dirty) return;
            lookup.Clear();
            if (entries != null)
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    var d = entries[i];
                    if (d != null && !string.IsNullOrEmpty(d.DefId))
                        lookup[d.DefId] = d;
                }
            }
            dirty = false;
        }
    }
}
