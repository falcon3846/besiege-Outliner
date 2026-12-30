using Modding;
using UnityEngine;
using UnityEngine.UI;

namespace OutlinerSpace
{
    public enum OutlinerTab
    {
        Hierarchy,
        Group,
        Sort
    }

    public static class OutlinerTabController
    {
        private static GameObject boundProjectObject;

        private static GameObject hierarchyTab;
        private static GameObject groupTab;
        private static GameObject sortTab;

        private static Image hierarchyButtonBg;
        private static Image groupButtonBg;
        private static Image sortButtonBg;

        // 元の UI JSON のボタン背景色に固定（UIFactory 保存時の色焼き込みを防ぐ）
        private static readonly Color normalTabColor = new Color(0.023529412f, 0.023529412f, 0.05490196f, 0.39215687f);
        private static readonly Color activeTabColor = new Color(0.18f, 0.36f, 0.55f, 0.85f);

        private static OutlinerTab currentTab = OutlinerTab.Hierarchy;

        public static OutlinerTab CurrentTab
        {
            get { return currentTab; }
        }

        public static void BindUI(Transform projectRoot)
        {
            if (projectRoot == null)
            {
                ClearUI();
                return;
            }

            // 同一オブジェクトへの二重リスナー登録を防止
            if (boundProjectObject == projectRoot.gameObject)
            {
                SwitchTab(currentTab);
                return;
            }

            ClearUI();
            boundProjectObject = projectRoot.gameObject;

            Transform mainPanel = projectRoot.Find("MainPanel");
            if (mainPanel == null)
            {
                mainPanel = OutlinerUIController.FindChildIgnoreCase(projectRoot, "MainPanel");
            }
            if (mainPanel == null)
            {
                ModConsole.Log("Outliner : 'MainPanel' が見つかりません。");
                return;
            }

            hierarchyTab = FindChildGameObject(mainPanel, "HierarchyTab");
            groupTab = FindChildGameObject(mainPanel, "GroupTab");
            sortTab = FindChildGameObject(mainPanel, "SortTab");

            hierarchyButtonBg = BindTabButton(mainPanel, "HierarchyButton", OutlinerTab.Hierarchy);
            groupButtonBg = BindTabButton(mainPanel, "GroupButton", OutlinerTab.Group);
            sortButtonBg = BindTabButton(mainPanel, "SortButton", OutlinerTab.Sort);

            SwitchTab(currentTab);
        }

        public static void ClearUI()
        {
            boundProjectObject = null;
            hierarchyTab = null;
            groupTab = null;
            sortTab = null;
            hierarchyButtonBg = null;
            groupButtonBg = null;
            sortButtonBg = null;
        }

        public static void SwitchTab(OutlinerTab tab)
        {
            currentTab = tab;

            SetActiveSafe(hierarchyTab, tab == OutlinerTab.Hierarchy);
            SetActiveSafe(groupTab, tab == OutlinerTab.Group);
            SetActiveSafe(sortTab, tab == OutlinerTab.Sort);

            SetButtonColor(hierarchyButtonBg, tab == OutlinerTab.Hierarchy);
            SetButtonColor(groupButtonBg, tab == OutlinerTab.Group);
            SetButtonColor(sortButtonBg, tab == OutlinerTab.Sort);

            if (tab == OutlinerTab.Hierarchy)
            {
                OutlinerListController.RequestRebuild();
            }
            else if (tab == OutlinerTab.Group)
            {
                OutlinerGroupListController.RequestRebuild();
            }
        }

        private static Image BindTabButton(Transform mainPanel, string buttonName, OutlinerTab targetTab)
        {
            Transform btnTransform = mainPanel.Find(buttonName);
            if (btnTransform == null)
            {
                btnTransform = OutlinerUIController.FindChildIgnoreCase(mainPanel, buttonName);
            }
            if (btnTransform == null)
            {
                ModConsole.Log("Outliner : '" + buttonName + "' が見つかりません。");
                return null;
            }

            Image bg = btnTransform.GetComponent<Image>();
            Button btn = btnTransform.GetComponent<Button>();
            if (btn != null)
            {
                Navigation nav = new Navigation();
                nav.mode = Navigation.Mode.None;
                btn.navigation = nav;

                OutlinerTab captured = targetTab;
                btn.onClick.AddListener(delegate
                {
                    SwitchTab(captured);
                });
            }
            else
            {
                ModConsole.Log("Outliner : '" + buttonName + "' に Button コンポーネントがありません。");
            }

            return bg;
        }

        private static GameObject FindChildGameObject(Transform parent, string name)
        {
            Transform t = parent.Find(name);
            if (t == null)
            {
                t = OutlinerUIController.FindChildIgnoreCase(parent, name);
            }
            return (t != null) ? t.gameObject : null;
        }

        private static void SetActiveSafe(GameObject obj, bool active)
        {
            if (obj != null && obj.activeSelf != active)
            {
                obj.SetActive(active);
            }
        }

        private static void SetButtonColor(Image img, bool isActive)
        {
            if (img == null) return;

            Color target = isActive ? activeTabColor : normalTabColor;
            if (img.color != target)
            {
                img.color = target;
            }
        }
    }
}