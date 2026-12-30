using Modding;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace OutlinerSpace
{
    public delegate void RenameSubmitHandler(string newName);

    public static class RenameWindowController
    {
        private const string RENAME_WINDOW_PATH = "MainPanel/RenameWindow";
        private const string INPUT_FIELD_NAME = "InputField";
        private const string SUBMIT_BUTTON_NAME = "SubmitButton";
        private const string TOP_BAR_NAME = "TopBar";

        private static GameObject boundProjectObject;
        private static GameObject renameWindowObject;
        private static InputField nameInputField;
        private static RenameSubmitHandler currentSubmitHandler;

        public static bool IsOpen
        {
            get { return renameWindowObject != null && renameWindowObject.activeSelf; }
        }

        public static void BindUI(Transform projectRoot)
        {
            if (projectRoot == null)
            {
                ClearUI();
                return;
            }

            if (boundProjectObject == projectRoot.gameObject)
            {
                Close();
                return;
            }

            ClearUI();
            boundProjectObject = projectRoot.gameObject;

            Transform windowT = projectRoot.Find(RENAME_WINDOW_PATH);
            if (windowT == null)
            {
                windowT = UIController.FindChildIgnoreCase(projectRoot, "RenameWindow");
            }
            if (windowT == null)
            {
                ModConsole.Log("Outliner : '" + RENAME_WINDOW_PATH + "' が見つかりません。");
                return;
            }

            renameWindowObject = windowT.gameObject;

            // InputField 取得
            Transform inputT = windowT.Find(INPUT_FIELD_NAME);
            if (inputT == null)
            {
                inputT = UIController.FindChildIgnoreCase(windowT, INPUT_FIELD_NAME);
            }
            if (inputT != null)
            {
                nameInputField = inputT.GetComponent<InputField>();
            }
            if (nameInputField == null)
            {
                nameInputField = windowT.GetComponentInChildren<InputField>(true);
            }
            if (nameInputField == null)
            {
                ModConsole.Log("Outliner : RenameWindow 内に InputField が見つかりません。");
            }

            // SubmitButton（rename）接続
            Transform submitT = windowT.Find(SUBMIT_BUTTON_NAME);
            if (submitT == null)
            {
                submitT = UIController.FindChildIgnoreCase(windowT, SUBMIT_BUTTON_NAME);
            }
            if (submitT != null)
            {
                Button submitBtn = submitT.GetComponent<Button>();
                if (submitBtn != null)
                {
                    Navigation nav = new Navigation();
                    nav.mode = Navigation.Mode.None;
                    submitBtn.navigation = nav;
                    submitBtn.onClick.AddListener(Submit);
                }
                else
                {
                    ModConsole.Log("Outliner : RenameWindow/SubmitButton に Button コンポーネントがありません。");
                }
            }
            else
            {
                ModConsole.Log("Outliner : RenameWindow 内に 'SubmitButton' が見つかりません。");
            }

            // TopBar 配下の閉じるボタン（X）接続
            BindCloseButton(windowT);

            // 初期状態は非表示
            Close();
        }

        public static void ClearUI()
        {
            currentSubmitHandler = null;
            boundProjectObject = null;
            renameWindowObject = null;
            nameInputField = null;
        }

        /// <summary>
        /// リネームウィンドウを開き、確定時に onSubmit を呼び出す
        /// </summary>
        public static void Open(string currentName, RenameSubmitHandler onSubmit)
        {
            if (renameWindowObject == null || nameInputField == null) return;

            currentSubmitHandler = onSubmit;
            renameWindowObject.SetActive(true);
            renameWindowObject.transform.SetAsLastSibling();

            nameInputField.text = (currentName != null) ? currentName : "";
            nameInputField.Select();
            nameInputField.ActivateInputField();
        }

        public static void Close()
        {
            currentSubmitHandler = null;

            if (EventSystem.current != null &&
                nameInputField != null &&
                EventSystem.current.currentSelectedGameObject == nameInputField.gameObject)
            {
                EventSystem.current.SetSelectedGameObject(null);
            }

            if (renameWindowObject != null && renameWindowObject.activeSelf)
            {
                renameWindowObject.SetActive(false);
            }
        }

        public static void Tick()
        {
            if (renameWindowObject == null) return;

            // UIFactory 側の閉じる処理などで非表示になった場合はコールバックを掃除する
            if (!renameWindowObject.activeSelf)
            {
                currentSubmitHandler = null;
                return;
            }

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                Close();
                return;
            }

            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
            {
                Submit();
            }
        }

        private static void Submit()
        {
            if (renameWindowObject == null || !renameWindowObject.activeSelf) return;

            string entered = (nameInputField != null && nameInputField.text != null)
                ? nameInputField.text.Replace("\r", "").Replace("\n", "").Trim()
                : "";

            RenameSubmitHandler handler = currentSubmitHandler;
            Close();

            if (!string.IsNullOrEmpty(entered) && handler != null)
            {
                handler(entered);
            }
        }

        private static void BindCloseButton(Transform windowT)
        {
            Transform topBarT = windowT.Find(TOP_BAR_NAME);
            if (topBarT == null)
            {
                topBarT = UIController.FindChildIgnoreCase(windowT, TOP_BAR_NAME);
            }
            if (topBarT == null) return;

            Button closeBtn = null;
            Transform closeT = UIController.FindChildIgnoreCase(topBarT, "CloseButton");
            if (closeT == null)
            {
                closeT = UIController.FindChildIgnoreCase(topBarT, "Close");
            }
            if (closeT != null)
            {
                closeBtn = closeT.GetComponent<Button>();
            }
            if (closeBtn == null)
            {
                closeBtn = topBarT.GetComponentInChildren<Button>(true);
            }

            if (closeBtn != null)
            {
                Navigation nav = new Navigation();
                nav.mode = Navigation.Mode.None;
                closeBtn.navigation = nav;
                closeBtn.onClick.AddListener(Close);
            }
        }
    }
}