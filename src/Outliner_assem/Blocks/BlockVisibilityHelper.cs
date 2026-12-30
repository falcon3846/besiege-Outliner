using System.Collections.Generic;
using UnityEngine;

namespace OutlinerSpace
{
    public static class BlockVisibilityHelper
    {
        private class HiddenBlockState
        {
            public List<Renderer> DisabledRenderers = new List<Renderer>();
            public List<Collider> DisabledColliders = new List<Collider>();
        }

        private static readonly Dictionary<BlockBehaviour, HiddenBlockState> hiddenBlocks =
            new Dictionary<BlockBehaviour, HiddenBlockState>();

        private static int visibilityVersion = 0;

        public static int HiddenCount
        {
            get
            {
                PruneDestroyedBlocks();
                return hiddenBlocks.Count;
            }
        }

        public static int VisibilityVersion
        {
            get { return visibilityVersion; }
        }

        public static bool IsHidden(BlockBehaviour bb)
        {
            return bb != null && hiddenBlocks.ContainsKey(bb);
        }

        public static bool IsEntryHidden(List<BlockBehaviour> entry)
        {
            if (entry == null || entry.Count == 0 || entry[0] == null) return false;
            return IsHidden(entry[0]);
        }

        public static bool SetEntryHidden(List<BlockBehaviour> entry, bool hide)
        {
            if (StatMaster.levelSimulating) return false;
            if (entry == null || entry.Count == 0) return false;

            bool changed = false;
            for (int i = 0; i < entry.Count; i++)
            {
                BlockBehaviour bb = entry[i];
                if (bb == null) continue;

                if (hide)
                {
                    if (HideBlockInternal(bb)) changed = true;
                }
                else
                {
                    if (ShowBlockInternal(bb)) changed = true;
                }
            }

            if (changed)
            {
                visibilityVersion++;
                if (hide)
                {
                    StripHiddenFromSelection();
                }
            }

            return changed;
        }

        public static bool SetGroupHidden(List<List<BlockBehaviour>> memberEntries, bool hide)
        {
            if (StatMaster.levelSimulating) return false;
            if (memberEntries == null || memberEntries.Count == 0) return false;

            bool changed = false;
            for (int i = 0; i < memberEntries.Count; i++)
            {
                List<BlockBehaviour> entry = memberEntries[i];
                if (entry == null) continue;

                for (int j = 0; j < entry.Count; j++)
                {
                    BlockBehaviour bb = entry[j];
                    if (bb == null) continue;

                    if (hide)
                    {
                        if (HideBlockInternal(bb)) changed = true;
                    }
                    else
                    {
                        if (ShowBlockInternal(bb)) changed = true;
                    }
                }
            }

            if (changed)
            {
                visibilityVersion++;
                if (hide)
                {
                    StripHiddenFromSelection();
                }
            }

            return changed;
        }

        public static int RestoreAllHiddenBlocks()
        {
            if (StatMaster.levelSimulating) return 0;

            int count = 0;
            foreach (KeyValuePair<BlockBehaviour, HiddenBlockState> pair in hiddenBlocks)
            {
                if (pair.Key != null)
                {
                    RestoreState(pair.Key, pair.Value);
                    count++;
                }
            }

            bool hadAny = (hiddenBlocks.Count > 0);
            hiddenBlocks.Clear();
            if (hadAny)
            {
                visibilityVersion++;
            }

            return count;
        }

        public static void ClearHiddenRecords()
        {
            if (hiddenBlocks.Count == 0) return;

            hiddenBlocks.Clear();
            visibilityVersion++;
        }

        /// <summary>
        /// 削除・再設置直前の古い BlockBehaviour 参照を非表示辞書から外す
        /// </summary>
        public static void ForgetBlockRecord(BlockBehaviour bb)
        {
            if (bb == null) return;
            if (hiddenBlocks.Remove(bb))
            {
                visibilityVersion++;
            }
        }

        /// <summary>
        /// 再設置された新しい BlockBehaviour 群のうち、元々非表示だったものを再度非表示にする
        /// </summary>
        public static void HideRecreatedBlocks(List<BlockBehaviour> blocksToHide)
        {
            if (StatMaster.levelSimulating) return;
            if (blocksToHide == null || blocksToHide.Count == 0) return;

            bool changed = false;
            for (int i = 0; i < blocksToHide.Count; i++)
            {
                BlockBehaviour bb = blocksToHide[i];
                if (bb != null && HideBlockInternal(bb))
                {
                    changed = true;
                }
            }

            if (changed)
            {
                visibilityVersion++;
                StripHiddenFromSelection();
            }
        }

        /// <summary>
        /// ボックス選択などで非表示ブロックが選択リストに混入した場合、即座に除外する
        /// </summary>
        public static void StripHiddenFromSelection()
        {
            if (StatMaster.levelSimulating) return;
            if (hiddenBlocks.Count == 0) return;

            PruneDestroyedBlocks();
            if (hiddenBlocks.Count == 0) return;

            if (AdvancedBlockEditor.Instance == null || AdvancedBlockEditor.Instance.selectionController == null)
            {
                return;
            }

            var sc = AdvancedBlockEditor.Instance.selectionController;
            List<BlockBehaviour> current = sc.MachineSelection;
            if (current == null || current.Count == 0) return;

            bool hasHidden = false;
            for (int i = 0; i < current.Count; i++)
            {
                if (IsHidden(current[i]))
                {
                    hasHidden = true;
                    break;
                }
            }

            if (!hasHidden) return;

            List<ISelectable> remaining = new List<ISelectable>();
            for (int i = 0; i < current.Count; i++)
            {
                BlockBehaviour bb = current[i];
                if (bb == null || IsHidden(bb)) continue;

                ISelectable selectable = bb as ISelectable;
                if (selectable != null && !remaining.Contains(selectable))
                {
                    remaining.Add(selectable);
                }
            }

            sc.DeselectAll(addToUndo: false);
            if (remaining.Count > 0)
            {
                sc.Select(new List<ISelectable>(), remaining);
            }
        }

        private static bool HideBlockInternal(BlockBehaviour bb)
        {
            if (bb == null || hiddenBlocks.ContainsKey(bb)) return false;

            HiddenBlockState state = new HiddenBlockState();
            List<int> rendererIndices = new List<int>();
            List<int> colliderIndices = new List<int>();

            Renderer[] renderers = bb.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r != null && r.enabled)
                {
                    r.enabled = false;
                    state.DisabledRenderers.Add(r);
                    rendererIndices.Add(i);
                }
            }

            Collider[] colliders = bb.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < colliders.Length; i++)
            {
                Collider c = colliders[i];
                if (c != null && c.enabled)
                {
                    c.enabled = false;
                    state.DisabledColliders.Add(c);
                    colliderIndices.Add(i);
                }
            }

            // 先に辞書へ登録してから Guard を付与（付与直後の Awake で自身を復元しないようにする）
            hiddenBlocks.Add(bb, state);

            HiddenBlockGuard guard = bb.GetComponent<HiddenBlockGuard>();
            if (guard == null)
            {
                guard = bb.gameObject.AddComponent<HiddenBlockGuard>();
            }
            guard.IsHiddenCopyGuardActive = true;
            guard.DisabledRendererIndices = rendererIndices.ToArray();
            guard.DisabledColliderIndices = colliderIndices.ToArray();

            return true;
        }

        private static bool ShowBlockInternal(BlockBehaviour bb)
        {
            if (bb == null) return false;

            HiddenBlockState state;
            if (!hiddenBlocks.TryGetValue(bb, out state))
            {
                return false;
            }

            RestoreState(bb, state);
            hiddenBlocks.Remove(bb);
            return true;
        }

        private static void RestoreState(BlockBehaviour bb, HiddenBlockState state)
        {
            if (state != null)
            {
                for (int i = 0; i < state.DisabledRenderers.Count; i++)
                {
                    Renderer r = state.DisabledRenderers[i];
                    if (r != null) r.enabled = true;
                }

                for (int i = 0; i < state.DisabledColliders.Count; i++)
                {
                    Collider c = state.DisabledColliders[i];
                    if (c != null) c.enabled = true;
                }
            }

            if (bb != null)
            {
                HiddenBlockGuard guard = bb.GetComponent<HiddenBlockGuard>();
                if (guard != null)
                {
                    guard.IsHiddenCopyGuardActive = false;
                    UnityEngine.Object.Destroy(guard);
                }
            }
        }

        private static void PruneDestroyedBlocks()
        {
            if (hiddenBlocks.Count == 0) return;

            List<BlockBehaviour> deadKeys = null;
            foreach (KeyValuePair<BlockBehaviour, HiddenBlockState> pair in hiddenBlocks)
            {
                if (pair.Key == null)
                {
                    if (deadKeys == null) deadKeys = new List<BlockBehaviour>();
                    deadKeys.Add(pair.Key);
                }
            }

            if (deadKeys == null) return;

            for (int i = 0; i < deadKeys.Count; i++)
            {
                hiddenBlocks.Remove(deadKeys[i]);
            }
            visibilityVersion++;
        }
    }

    /// <summary>
    /// シミュレーション開始時の Instantiate 複製直後に、複製側（シミュレーション用ブロック）の
    /// Renderer / Collider だけを復元する
    /// </summary>
    public class HiddenBlockGuard : MonoBehaviour
    {
        public bool IsHiddenCopyGuardActive;
        public int[] DisabledRendererIndices;
        public int[] DisabledColliderIndices;

        private void Awake()
        {
            if (!IsHiddenCopyGuardActive) return;

            BlockBehaviour bb = GetComponent<BlockBehaviour>();
            if (bb == null || BlockVisibilityHelper.IsHidden(bb)) return;

            if (DisabledRendererIndices != null)
            {
                Renderer[] renderers = bb.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < DisabledRendererIndices.Length; i++)
                {
                    int idx = DisabledRendererIndices[i];
                    if (idx >= 0 && idx < renderers.Length && renderers[idx] != null)
                    {
                        renderers[idx].enabled = true;
                    }
                }
            }

            if (DisabledColliderIndices != null)
            {
                Collider[] colliders = bb.GetComponentsInChildren<Collider>(true);
                for (int i = 0; i < DisabledColliderIndices.Length; i++)
                {
                    int idx = DisabledColliderIndices[i];
                    if (idx >= 0 && idx < colliders.Length && colliders[idx] != null)
                    {
                        colliders[idx].enabled = true;
                    }
                }
            }

            IsHiddenCopyGuardActive = false;
            UnityEngine.Object.Destroy(this);
        }
    }
}