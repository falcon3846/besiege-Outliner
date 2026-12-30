using System.Collections.Generic;
using Modding;
using UnityEngine;

namespace OutlinerSpace
{
    public static class OutlinerWarningOffsetController
    {
        private const string WARNING_CONTAINER_PATH = "HUD/Top/Align (Top Left)";
        private const string HEADER_NAME = "Header";
        private const string MAIN_PANEL_NAME = "MainPanel";

        // HUD 座標系では 0.1f ≒ 画面上 10px 相当
        private const float RIGHT_MARGIN_WORLD = 0.15f;
        private const float BELOW_HEADER_MARGIN_WORLD = 0.18f;
        private const float POSITION_EPSILON_SQR = 0.000001f;

        private static Transform warningContainer;
        private static RectTransform headerRect;
        private static RectTransform mainPanelRect;

        // ずらす対象（各警告直下の VIs 等の子 Transform）の初期 localPosition を記録
        private static readonly Dictionary<Transform, Vector3> baseLocalPositions =
            new Dictionary<Transform, Vector3>();

        private static readonly Vector3[] tempCorners = new Vector3[4];
        private static bool loggedMissingContainer = false;

        public static void BindUI(Transform projectRoot)
        {
            Clear();
            if (projectRoot == null) return;

            Transform headerT = projectRoot.Find(HEADER_NAME);
            if (headerT == null)
            {
                headerT = OutlinerUIController.FindChildIgnoreCase(projectRoot, HEADER_NAME);
            }
            headerRect = (headerT != null) ? headerT.GetComponent<RectTransform>() : null;

            Transform panelT = projectRoot.Find(MAIN_PANEL_NAME);
            if (panelT == null)
            {
                panelT = OutlinerUIController.FindChildIgnoreCase(projectRoot, MAIN_PANEL_NAME);
            }
            mainPanelRect = (panelT != null) ? panelT.GetComponent<RectTransform>() : null;

            warningContainer = OutlinerUIController.FindHudObject(WARNING_CONTAINER_PATH);
            if (warningContainer == null && !loggedMissingContainer)
            {
                loggedMissingContainer = true;
                ModConsole.Log("Outliner : '" + WARNING_CONTAINER_PATH + "' が見つかりません。");
            }
        }

        public static void Clear()
        {
            RestoreAllToBase();
            baseLocalPositions.Clear();
            warningContainer = null;
            headerRect = null;
            mainPanelRect = null;
            loggedMissingContainer = false;
        }

        public static void Tick()
        {
            if (warningContainer == null)
            {
                if (OutlinerUIController.CurrentProjectObject == null) return;
                warningContainer = OutlinerUIController.FindHudObject(WARNING_CONTAINER_PATH);
                if (warningContainer == null) return;
            }

            Vector3 worldShift = ComputeDesiredWorldShift();
            ApplyWorldShift(worldShift);
        }

        private static Vector3 ComputeDesiredWorldShift()
        {
            GameObject projectObj = OutlinerUIController.CurrentProjectObject;

            // Outliner 自体が非表示（シミュレーション中等）なら元のバニラ位置へ戻す
            if (projectObj == null || !projectObj.activeInHierarchy || StatMaster.levelSimulating)
            {
                return Vector3.zero;
            }

            if (OutlinerUIController.IsMainPanelOpen)
            {
                // 展開中：警告を Outliner の右隣へ移動
                float rightEdgeX;
                if (!TryGetOutlinerRightEdgeWorldX(out rightEdgeX))
                {
                    return Vector3.zero;
                }

                float shiftX = (rightEdgeX - warningContainer.position.x) + RIGHT_MARGIN_WORLD;
                if (shiftX < 0f) shiftX = 0f;
                return new Vector3(shiftX, 0f, 0f);
            }
            else
            {
                // 折りたたみ中：警告を Header の下へ移動
                float headerHeight;
                if (!TryGetHeaderWorldHeight(out headerHeight))
                {
                    return Vector3.zero;
                }

                float shiftY = -(headerHeight + BELOW_HEADER_MARGIN_WORLD);
                return new Vector3(0f, shiftY, 0f);
            }
        }

        private static bool TryGetOutlinerRightEdgeWorldX(out float maxX)
        {
            maxX = 0f;
            bool found = false;

            if (headerRect != null && headerRect.gameObject.activeInHierarchy)
            {
                float hMaxX;
                if (TryGetRectMaxX(headerRect, out hMaxX))
                {
                    maxX = hMaxX;
                    found = true;
                }
            }

            if (mainPanelRect != null && mainPanelRect.gameObject.activeInHierarchy)
            {
                float pMaxX;
                if (TryGetRectMaxX(mainPanelRect, out pMaxX))
                {
                    if (!found || pMaxX > maxX)
                    {
                        maxX = pMaxX;
                    }
                    found = true;
                }
            }

            return found;
        }

        private static bool TryGetRectMaxX(RectTransform rt, out float maxX)
        {
            maxX = 0f;
            if (rt == null || rt.rect.width <= 0.01f) return false;

            rt.GetWorldCorners(tempCorners);
            float m = tempCorners[0].x;
            for (int i = 1; i < 4; i++)
            {
                if (tempCorners[i].x > m) m = tempCorners[i].x;
            }
            maxX = m;
            return true;
        }

        private static bool TryGetHeaderWorldHeight(out float height)
        {
            height = 0f;
            if (headerRect == null || !headerRect.gameObject.activeInHierarchy) return false;
            if (headerRect.rect.height <= 0.01f) return false;

            headerRect.GetWorldCorners(tempCorners);
            float minY = tempCorners[0].y;
            float maxY = tempCorners[0].y;
            for (int i = 1; i < 4; i++)
            {
                if (tempCorners[i].y < minY) minY = tempCorners[i].y;
                if (tempCorners[i].y > maxY) maxY = tempCorners[i].y;
            }

            height = maxY - minY;
            return (height > 0.001f);
        }

        private static void ApplyWorldShift(Vector3 worldShift)
        {
            if (warningContainer == null) return;

            for (int i = 0; i < warningContainer.childCount; i++)
            {
                Transform warningRoot = warningContainer.GetChild(i);
                if (warningRoot == null) continue;

                // 警告ルート本体の配置／縦積み処理と競合しないよう、直下の子（VIs 等）をずらす
                if (warningRoot.childCount > 0)
                {
                    for (int j = 0; j < warningRoot.childCount; j++)
                    {
                        Transform child = warningRoot.GetChild(j);
                        if (child != null)
                        {
                            ApplyShiftToTarget(child, worldShift);
                        }
                    }
                }
                else
                {
                    ApplyShiftToTarget(warningRoot, worldShift);
                }
            }
        }

        private static void ApplyShiftToTarget(Transform target, Vector3 worldShift)
        {
            if (target == null || target.parent == null) return;

            Vector3 basePos;
            if (!baseLocalPositions.TryGetValue(target, out basePos))
            {
                basePos = target.localPosition;
                baseLocalPositions.Add(target, basePos);
            }

            Vector3 localOffset = Vector3.zero;
            if (worldShift.sqrMagnitude > POSITION_EPSILON_SQR)
            {
                Vector3 parentScale = target.parent.lossyScale;
                if (Mathf.Abs(parentScale.x) < 0.0001f || Mathf.Abs(parentScale.y) < 0.0001f)
                {
                    return;
                }
                localOffset = target.parent.InverseTransformVector(worldShift);
            }

            Vector3 desired = basePos + localOffset;
            if ((target.localPosition - desired).sqrMagnitude > POSITION_EPSILON_SQR)
            {
                target.localPosition = desired;
            }
        }

        private static void RestoreAllToBase()
        {
            foreach (KeyValuePair<Transform, Vector3> pair in baseLocalPositions)
            {
                if (pair.Key != null)
                {
                    pair.Key.localPosition = pair.Value;
                }
            }
        }
    }
}