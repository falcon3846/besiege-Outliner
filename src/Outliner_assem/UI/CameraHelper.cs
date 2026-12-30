using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace OutlinerSpace
{
    public static class CameraHelper
    {
        private const float FOCUS_GRACE_SECONDS = 1.0f;

        private static readonly List<RaycastResult> raycastResults = new List<RaycastResult>();
        private static MouseOrbit cachedOrbit = null;
        private static MouseOrbit lockedOrbit = null;
        private static float focusGraceUntil = 0f;

        public static void Clear()
        {
            Unlock();
            cachedOrbit = null;
            focusGraceUntil = 0f;
        }

        public static void Unlock()
        {
            if (lockedOrbit != null)
            {
                lockedOrbit.enabled = true;
                lockedOrbit = null;
            }
        }

        public static void Tick()
        {
            if (StatMaster.levelSimulating || !Mod.CanUseMod())
            {
                Unlock();
                return;
            }
            if (DragDropHelper.IsDragging)
            {
                Lock();
                return;
            }

            bool pointerOver = IsPointerOverOutliner();
            bool hasCameraInput =
                Mathf.Abs(Input.GetAxis("Mouse ScrollWheel")) > 0.0001f ||
                Input.GetMouseButton(1) ||
                Input.GetMouseButton(2);

            // フォーカス直後の猶予時間中は、ホイール／ドラッグ入力がない限り移動を許可
            bool allowFocusMotion = (Time.unscaledTime < focusGraceUntil) && !hasCameraInput;
            bool shouldLock = pointerOver && !allowFocusMotion;

            if (shouldLock)
            {
                Lock();
            }
            else
            {
                Unlock();
            }
        }

        public static void FocusBlock(BlockBehaviour block)
        {
            if (block == null || StatMaster.levelSimulating) return;

            MouseOrbit orbit = GetMouseOrbit();
            if (orbit == null) return;

            // フォーカス移動が動作するよう一時的にロックを解除
            focusGraceUntil = Time.unscaledTime + FOCUS_GRACE_SECONDS;
            Unlock();

            orbit.FocusBlock(block);
        }

        private static void Lock()
        {
            if (lockedOrbit != null)
            {
                if (lockedOrbit.enabled)
                {
                    lockedOrbit.enabled = false;
                }
                return;
            }

            MouseOrbit orbit = GetMouseOrbit();
            if (orbit == null || !orbit.enabled) return;

            orbit.enabled = false;
            lockedOrbit = orbit;
        }

        private static MouseOrbit GetMouseOrbit()
        {
            if (cachedOrbit != null) return cachedOrbit;

            Camera mainCam = Camera.main;
            if (mainCam != null)
            {
                cachedOrbit = mainCam.GetComponent<MouseOrbit>();
            }
            if (cachedOrbit == null)
            {
                cachedOrbit = UnityEngine.Object.FindObjectOfType<MouseOrbit>();
            }
            return cachedOrbit;
        }

        private static bool IsPointerOverOutliner()
        {
            GameObject projectObj = UIController.CurrentProjectObject;
            if (projectObj == null || !projectObj.activeInHierarchy) return false;
            if (EventSystem.current == null) return false;

            PointerEventData eventData = new PointerEventData(EventSystem.current);
            eventData.position = Input.mousePosition;
            raycastResults.Clear();
            EventSystem.current.RaycastAll(eventData, raycastResults);

            Transform root = projectObj.transform;
            for (int i = 0; i < raycastResults.Count; i++)
            {
                GameObject hit = raycastResults[i].gameObject;
                if (hit != null && hit.transform.IsChildOf(root))
                {
                    return true;
                }
            }
            return false;
        }
    }
}