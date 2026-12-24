using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using Object = UnityEngine.Object;

namespace CIM2.Bus
{
    public delegate string ApplyBusTimetable(BusTimetableDraft draft);
    public delegate bool IsBusTimetableCurrent();
    public delegate void OpenLegacyBusTimetable();
    public delegate BusTimetableCopySource BusTimetableCopyFrom(int sourceIndex);
    public delegate BusTimetableCopySource BusTimetableReadDefaults();
    public delegate string[] BusTimetableReadTemplateNames();
    public delegate BusTimetableCopySource BusTimetableReadTemplate(string name);
    public delegate string BusTimetableSaveTemplate(string name, BusTimetableDraft draft);
    public delegate void CloseBusTemplateEditor();

    public sealed class BusTimetableCopySource
    {
        public ServicePeriod[][] Down;
        public ServicePeriod[][] Up;
    }

    public sealed class BusTimetableBinding
    {
        public string LineName;
        public string LineNumber;
        public int SecondaryDepotIndex = -1;
        public bool DualDispatch;
        public bool LegacyMode;
        public bool AllowCustomTrain;
        public ServicePeriod[][] Down;
        public ServicePeriod[][] Up;
        public ApplyBusTimetable Apply;
        public OpenLegacyBusTimetable OpenLegacy;
        public IsBusTimetableCurrent IsCurrent;
        public string[] CopySourceNames;
        public string[] CopySourceNumbers;
        public BusTimetableCopyFrom ReadCopySource;
        public BusTimetableReadDefaults ReadDefaults;
        public ConfirmDialog ConfirmPrefab;
        public InputDialog NameDialogPrefab;
        public BusTimetableReadTemplateNames ReadTemplateNames;
        public BusTimetableReadTemplate ReadTemplate;
        public BusTimetableSaveTemplate SaveTemplate;
        public bool EditingTemplate;
        public string TemplateName;
        public UISprite[] PeriodIcons;
        public CloseBusTemplateEditor Closed;
    }

    public sealed class BusTimetableDraft
    {
        public readonly bool DualDispatch;
        public readonly bool LegacyMode;
        public readonly int SecondaryDepotIndex;
        private readonly DaySchedule[] down;
        private readonly DaySchedule[] up;

        internal BusTimetableDraft(bool dualDispatch, bool legacyMode, int secondaryDepotIndex,
            DaySchedule[] down, DaySchedule[] up)
        {
            DualDispatch = dualDispatch;
            LegacyMode = legacyMode;
            SecondaryDepotIndex = secondaryDepotIndex;
            this.down = down;
            this.up = up;
        }

        public DaySchedule GetDay(Direction direction, int operatingDay)
        {
            return (direction == Direction.Down ? down : up)[operatingDay];
        }
    }

    public sealed class BusTimetableWindow : MonoBehaviour
    {
        private const int VisiblePeriodRows = 15;
        private const int PeriodHeight = 28;
        private const int ShiftHeaderExtra = 4;
        private const int EditorWidth = 790;
        private const int FooterGap = 10;
        private const int FooterMargin = 11;
        private const int CopyButtonWidth = 104;
        private const int ConfirmButtonWidth = 130;
        internal const int FooterDropdownWidth =
            (EditorWidth - 2 * FooterMargin - 4 * FooterGap - CopyButtonWidth - 2 * ConfirmButtonWidth) / 2;
        private readonly List<Transform> header = new List<Transform>();
        private DropdownBox defaultSource;
        private string selectedDefaultName;
        private int editorHeight;
        private int errorDirection;
        private int validationGroup;
        private string templateNameText;
        private InputDialog templateNameDialog;
        private Button templateNameButton;
        private BusTimetableWindow templateEditor;
        private int headerShift;
        private static int modalWindows;
        private static int lastModalFrame = -1;
        private static readonly int[] GroupDays = { 1, 5, 6, 0 };

        private static readonly int[] DayGroups = { 3, 0, 0, 0, 0, 1, 2 };
        private static readonly string[] DayNames = { "周日", "周一", "周二", "周三", "周四", "周五", "周六" };
        private readonly DirectionControls[] directions = new DirectionControls[2];
        private readonly Button[] groupButtons = new Button[4];
        private TimetablePage[,] pages;
        private TimetableDialog prefab;
        private TimetableDialog window;
        private BusTimetableBinding binding;
        private BusTimetablePreview preview;
        private CustomizeDialog trainPopup;
        private TimetableRowDraft customTrainDraft;
        private PeriodControl customTrainControl;
        private Button legacyButton;
        private Button previewButton;
        private Button applyButton;
        private Button copyButton;
        private Button defaultButton;
        private DropdownBox copySource;
        private BusTimetableSearchMenu searchMenu;
        private BusTimetableSearchField defaultSearchField;
        private BusTimetableSearchField copySearchField;
        private UILabel status;
        private int group;
        private bool updating;
        private bool legacyMode;
        private bool closing;
        private bool quitting;
        private bool initialized;
        private bool capturesMapSelection;
        private GameObject previewEditorCover;
        private ConfirmDialog legacyConfirmation;
        private ConfirmDialog removeConfirmation;
        private TimetablePage removePage;
        private int removeIndex;

        public DialogWindow NativeWindow { get { return window; } }

        public static BusTimetableWindow Open(TimetableDialog prefab, BusTimetableBinding binding)
        {
            if (prefab == null) throw new ArgumentNullException("prefab");
            if (binding == null) throw new ArgumentNullException("binding");
            TimetableDialog window = (TimetableDialog)((DialogWindow)prefab).CreateInstance();
            try
            {
                var editor = (BusTimetableWindow)window.gameObject.AddComponent(typeof(BusTimetableWindow));
                editor.prefab = prefab;
                editor.window = window;
                editor.binding = binding;
                editor.Build();
                editor.initialized = true;
                editor.OnEnable();
                return editor;
            }
            catch
            {
                window.gameObject.SetActive(false);
                Object.Destroy(window.gameObject);
                throw;
            }
        }

        internal static TimetableDialog OpenFailure(TimetableDialog prefab)
        {
            var native = (TimetableDialog)((DialogWindow)prefab).CreateInstance();
            var editor = (BusTimetableWindow)native.gameObject.AddComponent(typeof(BusTimetableWindow));
            editor.window = native;
            native.gameObject.name = "Bus Timetable Error";
            NativeTimetableControls.Frame(native, 460, 130, TimetableText.Local("时刻表", "Timetable"), "OnBusClose", true);
            UILabel message = NativeTimetableControls.Label(prefab.m_titleLabel, native.transform, -215, 7,
                TimetableText.Local("无法打开新时刻表。请重新选择线路后再试。",
                    "Cannot open the new timetable. Select the line again and retry."));
            message.lineWidth = 430;
            message.multiLine = true;
            NativeTimetableControls.Push(prefab, native.transform, 155, -42, 120,
                TimetableText.Local("关闭", "Close"), native.gameObject, "OnBusClose", null);
            NativeTimetableControls.PrioritizeDialogHits(native.transform);
            editor.initialized = true;
            editor.OnEnable();
            return native;
        }

        private void Build()
        {
            gameObject.name = "Bus Timetable Editor";
            pages = CreatePages(binding.Down, binding.Up);
            legacyMode = binding.LegacyMode;
            NativeTimetableControls.Frame(window, 790, 418,
                EditorTitle(binding,binding.TemplateName), "OnBusClose", true);

            legacyButton = NativeTimetableControls.Push(prefab, transform, -320, 167, 130,
                TimetableText.Local("使用原时刻表", "Legacy Timetable"), gameObject, "OnBusLegacy", null);
            previewButton = NativeTimetableControls.Push(prefab, transform, 320, 167, 130,
                TimetableText.Local("时刻表预览", "Preview Timetable"), gameObject, "OnBusPreview", null);

            for (int i = 0; i < groupButtons.Length; i++)
                groupButtons[i] = NativeTimetableControls.Push(prefab, transform, -187.5f + i * 125, 167,
                    115, TimetableText.Group(i), gameObject, "OnBusGroup", i);

            header.Add(legacyButton.transform);
            header.Add(previewButton.transform);
            foreach (Button button in groupButtons) header.Add(button.transform);

            directions[0] = BuildDirection(0, binding.DualDispatch ? -195 : 0, TimetableText.Local("下行", "Outbound"));
            if (binding.DualDispatch) directions[1] = BuildDirection(1, 195, TimetableText.Local("上行", "Inbound"));

            status = NativeTimetableControls.Label(prefab.m_titleLabel, transform, -385, -167, String.Empty);
            status.color = new Color(1f, 0.7f, 0.52f, 1f);
            status.lineWidth = 750;
            status.multiLine = false;
            applyButton = NativeTimetableControls.Footer(window, "OK Button", "OnBusApply");
            defaultButton = NativeTimetableControls.Footer(window, "Default Button", "OnBusDefault");
            copyButton = NativeTimetableControls.Footer(window, "Copy Button", "OnBusCopy");
            Button cancelButton = NativeTimetableControls.Footer(window, "Cancel Button", "OnBusClose");
            if (TimetableText.English)
                NativeTimetableControls.SetText((UILabel)copyButton.GetComponentInChildren(typeof(UILabel)), "Copy From");
            float[] footer = FooterCenters();
            NativeTimetableControls.Place(applyButton, footer[3], 0, ConfirmButtonWidth);
            NativeTimetableControls.Place(cancelButton, footer[4], 0, ConfirmButtonWidth);
            NativeTimetableControls.Place(copyButton, footer[1], 0, CopyButtonWidth);
            defaultSource = NativeTimetableControls.Preference(prefab, transform, footer[0], 0);
            defaultSource.m_target = null;
            NativeTimetableControls.CompactDropdown(defaultSource, FooterDropdownWidth);
            BindMenuArrow(defaultSource, "OnBusDefaultMenu");
            RefreshTemplateChoices(null);
            defaultSearchField = BusTimetableSearchField.Attach(defaultSource, this, true);
            if (binding.EditingTemplate)
            {
                templateNameButton = NativeTimetableControls.Push(prefab, transform, -320, 167, 130,
                    TimetableText.Local("重命名", "Rename"), gameObject, "OnBusNameTemplate", null);
                header.Add(templateNameButton.transform);
                templateNameText=binding.TemplateName ?? String.Empty;
            }
            copySource = window.m_copyDropdown;
            NativeTimetableControls.CompactDropdown(copySource, FooterDropdownWidth);
            NativeTimetableControls.Move(copySource.transform, footer[2], 0);
            copySource.m_target = null;
            copySource.m_listObject = null;
            copySource.m_options = CopyLabels(binding);
            BindMenuArrow(copySource, "OnBusCopyMenu");
            copySource.gameObject.SetActive(true);
            if (copySource.m_options.Length == 0) copySource.m_label.text = TimetableText.Local("没有可复制的线路", "No routes to copy");
            else copySource.SetValue(0);
            copySearchField = BusTimetableSearchField.Attach(copySource, this, false);

            LoadPage(true);
            NativeTimetableControls.PrioritizeDialogHits(transform);
        }

        private DirectionControls BuildDirection(int directionIndex, int x, string caption)
        {
            bool dual = binding.DualDispatch;
            int headingY = dual ? 146 - ShiftHeaderExtra / 2 : 147;
            if (dual && !TimetableText.English)
                header.Add(NativeTimetableControls.Label(prefab.m_titleLabel, transform, x - 190, headingY, caption).transform);
            header.Add(NativeTimetableControls.Label(prefab.m_titleLabel, transform, x - (dual ? (TimetableText.English ? 190 : 161) : 384), headingY,
                TimetableText.English && dual ? caption + " start" : TimetableText.Local("开始", "Start")).transform);
            header.Add(NativeTimetableControls.Label(prefab.m_titleLabel, transform, x - (dual ? (TimetableText.English ? 92 : 102) : 247), headingY, TimetableText.Local("结束", "End")).transform);
            header.Add(NativeTimetableControls.Label(prefab.m_titleLabel, transform, x - (dual ? 32 : 110), headingY, TimetableText.Local("间隔/分", dual ? "Headway" : "Headway (min)")).transform);
            header.Add(NativeTimetableControls.Label(prefab.m_titleLabel, transform, x + (dual ? 32 : 104), headingY, TimetableText.Local("车型偏好", "Vehicle size")).transform);
            var direction = new DirectionControls();
            if (dual) BuildShiftButtons(direction, directionIndex, x + 168, headingY);
            GameObject[] cells = NativeTimetableControls.PeriodRows(prefab, window, x, -11, dual ? 380 : 770);
            direction.Root = cells[0].transform.parent.gameObject;
            direction.Count = NativeTimetableControls.Label(prefab.m_titleLabel, transform, x - (dual ? 190 : 385), 0, String.Empty);
            direction.CountX = direction.Count.transform.localPosition.x;
            direction.Count.lineWidth = dual ? 120 : 240;
            direction.Count.multiLine = false;
            direction.Warning = NativeTimetableControls.Label(prefab.m_titleLabel, transform, x - 32, 0, String.Empty);
            direction.Warning.pivot = UIWidget.Pivot.Center;
            direction.Warning.lineWidth = dual ? 168 : 420;
            direction.Warning.multiLine = false;
            direction.Warning.color = new Color(1f, 0.32f, 0.32f, 1f);
            direction.Scroll = NativeTimetableControls.PreviewScroll(prefab, window, x, 0,
                (dual ? 380 : 770), VisiblePeriodRows * PeriodHeight, Calendar.MaxPeriods * PeriodHeight);
            // Interactive editor rows already forward wheel events. Restrict the
            // viewport hit area to the scrollbar gutter so it cannot cover inputs.
            var scrollHit = (BoxCollider)direction.Scroll.m_scrollArea.collider;
            Vector3 hitSize = scrollHit.size;
            scrollHit.size = new Vector3(12, hitSize.y, hitSize.z);
            Vector3 hitCenter = scrollHit.center;
            scrollHit.center = new Vector3((dual ? 380 : 770) / 2f - 6, hitCenter.y, hitCenter.z);
            direction.Scroll.m_scrollArea.transform.parent = direction.Root.transform;
            NativeTimetableControls.Move(direction.Scroll.m_scrollArea.transform, 0, 0);
            for (int action = 0; action < direction.Actions.Length; action++)
                direction.Actions[action] = NativeTimetableControls.IconButton(prefab, transform,
                    x + (dual ? 80 : 275) + 32 * action, 0, binding.PeriodIcons[action],
                    gameObject, "OnBusPeriodAction", directionIndex * 4 + action);
            direction.Cells = cells;
            direction.Extent = direction.Scroll.m_scrollArea.transform.Find("Timetable Content Extent");
            foreach (GameObject cell in cells) cell.SetActive(false);
            return direction;
        }

        private void BuildShiftButtons(DirectionControls controls, int side, int x, int y)
        {
            UILabel caption = NativeTimetableControls.Label(prefab.m_titleLabel, transform, x - 13, y,
                TimetableText.Local("整体调时", "Shift"));
            caption.pivot = UIWidget.Pivot.Right;
            caption.multiLine = false;
            controls.ShiftCaption = caption;
            header.Add(caption.transform);
            for (int i = 0; i < 2; i++)
            {
                int step = i == 0 ? 1 : -1;
                Transform source = prefab.m_intervalEdit.transform.Find(i == 0 ? "Up Button" : "Down Button");
                const float scale = TimetableValueInput.ArrowPercent / 100f;
                GameObject clone = NativeTimetableControls.Clone(source, transform, x,
                    y + step * (TimetableValueInput.ArrowSpacing / 2f));
                clone.transform.localScale = new Vector3(scale, scale, 1);
                var arrow = (RepeatingButton)clone.GetComponent(typeof(RepeatingButton));
                arrow.m_target = gameObject;
                arrow.m_event = "OnBusShift";
                arrow.m_object = (side + 1) * step;
                clone.name = "Bus Shift " + side + (step > 0 ? " Later" : " Earlier");
                var tip = (Tooltip)clone.GetComponent(typeof(Tooltip));
                if (tip == null) tip = (Tooltip)clone.AddComponent(typeof(Tooltip));
                tip.m_tooltipText = step > 0
                    ? TimetableText.Local("当前日期组的本方向全部时段推迟 1 分钟，按住连续调整", "Move this direction one minute later for these days. Hold to repeat.")
                    : TimetableText.Local("当前日期组的本方向全部时段提前 1 分钟，按住连续调整", "Move this direction one minute earlier for these days. Hold to repeat.");
                if (i == 0) controls.Later = arrow;
                else controls.Earlier = arrow;
                header.Add(clone.transform);
            }
        }

        // Keep the native grid, but only populate the rows the user opens.
        // Reuse these controls across day groups and after row removal.
        private void EnsurePeriodRows(DirectionControls direction, int directionIndex, int count)
        {
            bool dual = binding.DualDispatch;
            GameObject[] cells = direction.Cells;
            for (int i = direction.Built; i < count; i++)
            {
                cells[i].SetActive(true);
                Transform item = cells[i].transform;
                var row = new PeriodControl();
                row.Background = (TimetableHour)cells[i].GetComponent(typeof(TimetableHour));
                // TimetableHour carries two empty preview labels. The editor has its own fields.
                if (row.Background.m_label1.transform.parent == item) row.Background.m_label1.gameObject.SetActive(false);
                if (row.Background.m_label2.transform.parent == item) row.Background.m_label2.gameObject.SetActive(false);
                var selection = (BusTimetablePeriodInput)cells[i].AddComponent(typeof(BusTimetablePeriodInput));
                selection.Owner = this;
                selection.Direction = directionIndex;
                selection.Index = i;
                row.Selection = selection;
                cells[i].collider.enabled = true;
                row.Start = TimetableValueInput.Create(prefab.m_startEdit, item, dual ? -145 : -334, TimetableValue.Start, this, 0, dual ? 68 : 100);
                row.End = TimetableValueInput.Create(prefab.m_endEdit, item, dual ? -69 : -196, TimetableValue.End, this, 0, dual ? 68 : 100);
                row.Interval = TimetableValueInput.Create(prefab.m_intervalEdit, item, dual ? -6 : -60, TimetableValue.Interval, this, 0, dual ? 48 : 100);
                row.Stopped = NativeTimetableControls.Check(prefab, item, dual ? 145 : 330, 0, gameObject, "OnBusRow");
                row.Preference = NativeTimetableControls.Preference(prefab, item, dual ? 77 : 184, 0);
                NativeTimetableControls.CompactDropdown(row.Preference, dual ? 94 : 160);
                var fleetInput = (BusTimetableFleetInput)row.Preference.gameObject.AddComponent(typeof(BusTimetableFleetInput));
                fleetInput.Owner = this;
                fleetInput.DirectionIndex = directionIndex;
                fleetInput.PeriodIndex = i;
                row.StopLabel = NativeTimetableControls.Label(prefab.m_titleLabel, item, dual ? 157 : 337, 0, TimetableText.Local("停运", dual ? "Off" : "No service"));
                row.Start.Selection = row.End.Selection = row.Interval.Selection = selection;
                row.Stopped.eventReceiver = selection.gameObject;
                NativeTimetableControls.LayerPeriod(cells[i], window.m_background.depth);
                foreach (Collider collider in cells[i].GetComponentsInChildren(typeof(Collider)))
                {
                    var wheel = (BusTimetablePreviewScroll)collider.gameObject.AddComponent(typeof(BusTimetablePreviewScroll));
                    wheel.Scroll = direction.Scroll;
                }
                direction.Rows[i] = row;
                direction.Built++;
            }
        }

        private static ServicePeriod[] DayPeriods(ServicePeriod[][] week, int operatingDay)
        {
            return week != null && operatingDay < week.Length && week[operatingDay] != null
                ? week[operatingDay] : Calendar.CreateDefaultPeriods();
        }

        private static TimetablePage[,] CreatePages(ServicePeriod[][] down, ServicePeriod[][] up)
        {
            var result = new TimetablePage[2, GroupDays.Length];
            for (int groupIndex = 0; groupIndex < GroupDays.Length; groupIndex++)
            {
                result[0, groupIndex] = new TimetablePage(down, groupIndex);
                result[1, groupIndex] = new TimetablePage(up, groupIndex);
            }
            return result;
        }

        private void Update()
        {
            if (!closing && binding != null && binding.IsCurrent != null && !binding.IsCurrent()) Close();
            if (closing || !initialized) return;
            for (int i = 0; i < directions.Length; i++)
                if (directions[i] != null) directions[i].RefreshVisible(pages[i, group]);
        }

        public static bool BlocksMapSelection()
        {
            // The native world tool handles mouse events independently of NGUI
            // hover. Keep the closing click reserved until this frame is over.
            if (modalWindows > 0) return true;
            if (lastModalFrame < 0) return false;
            if (Time.frameCount == lastModalFrame) return true;
            lastModalFrame = -1;
            return false;
        }

        private void OnEnable()
        {
            if (!initialized || capturesMapSelection || closing || !gameObject.activeInHierarchy) return;
            capturesMapSelection = true;
            modalWindows++;
        }

        private void OnDisable()
        {
            if (!capturesMapSelection) return;
            capturesMapSelection = false;
            modalWindows--;
            lastModalFrame = Time.frameCount;
        }

        private void OnApplicationQuit()
        {
            quitting = true;
        }

        private void OnDestroy()
        {
            closing = true;
            OnDisable();
            // Only the visible window receives OnApplicationQuit. Whichever
            // window is destroyed first must leave the other's inputs alone.
            if (quitting || (templateEditor != null && templateEditor.quitting)) return;
            ClosePreview();
            CloseCopyMenu();
            CloseTrain();
            if (templateEditor != null) templateEditor.Close();
            if (legacyConfirmation != null) Object.Destroy(legacyConfirmation.gameObject);
            if (removeConfirmation != null) Object.Destroy(removeConfirmation.gameObject);
            if (templateNameDialog != null) Object.Destroy(templateNameDialog.gameObject);
            if (binding != null && binding.Closed != null) binding.Closed();
        }

        public void Focus()
        {
            if (!closing) window.BringToFront(false);
        }

        public void Close()
        {
            if (closing) return;
            closing = true;
            ClosePreview();
            CloseCopyMenu();
            CloseTrain();
            if (templateNameDialog != null) Object.Destroy(templateNameDialog.gameObject);
            foreach (DirectionControls controls in directions)
                if (controls != null) controls.Deselect();
            gameObject.SetActive(false);
            Object.Destroy(gameObject);
        }

        private void ClosePreview()
        {
            if (preview != null) preview.Close();
            preview = null;
        }

        internal void PreviewClosed(BusTimetablePreview closed)
        {
            if (!object.ReferenceEquals(preview, closed)) return;
            preview = null;
            if (previewEditorCover != null) previewEditorCover.SetActive(true);
            previewEditorCover = null;
        }

        private void CapturePage()
        {
            for (int i = 0; i < directions.Length; i++)
                if (directions[i] != null) directions[i].Capture(pages[i, group]);
        }

        private void LoadPage(bool resetScroll)
        {
            updating = true;
            bool grew = false;
            for (int i = 0; i < directions.Length; i++)
            {
                DirectionControls direction = directions[i];
                if (direction == null) continue;
                TimetablePage page = pages[i, group];
                if (direction.Built < page.Rows.Length)
                {
                    EnsurePeriodRows(direction, i, page.Rows.Length);
                    grew = true;
                }
                direction.Load(page, resetScroll, binding.AllowCustomTrain);
            }
            if (grew && initialized) NativeTimetableControls.PrioritizeDialogHits(transform);
            updating = false;
            RefreshCounts();
            LayoutPeriods();
            RefreshButtons();
            RefreshPreview(false);
        }

        private void LayoutPeriods()
        {
            int visible = pages[0, group].Rows.Length;
            if (binding.DualDispatch) visible = Math.Max(visible, pages[1, group].Rows.Length);
            visible = VisibleEditorRows(visible);
            int extra = binding.DualDispatch ? ShiftHeaderExtra : 0;
            int height = editorHeight = 142 + extra + visible * PeriodHeight;
            int shift = (height - 418) / 2;
            NativeTimetableControls.ResizeFrame(window, EditorWidth, height);
            foreach (Transform control in header)
                NativeTimetableControls.Move(control, control.localPosition.x, control.localPosition.y + shift - headerShift);
            headerShift = shift;
            float toolsY = height / 2f - 88 - extra - visible * PeriodHeight;
            float footerY = -height / 2f + 23;
            for (int i = 0; i < directions.Length; i++)
            {
                DirectionControls controls = directions[i];
                if (controls == null) continue;
                NativeTimetableControls.Move(controls.Root.transform, controls.Root.transform.localPosition.x,
                    height / 2f - 86 - extra);
                NativeTimetableControls.Move(controls.Scroll.m_scrollArea.transform, 0,
                    -(VisiblePeriodRows - 1) * PeriodHeight / 2f);
                NativeTimetableControls.Move(controls.Count.transform, controls.CountX, toolsY);
                NativeTimetableControls.Move(controls.Warning.transform, controls.Warning.transform.localPosition.x, toolsY);
                foreach (Button button in controls.Actions)
                    NativeTimetableControls.Move(button.transform, button.transform.localPosition.x, toolsY);
            }
            NativeTimetableControls.Move(status.transform, -385, toolsY - 19);
            NativeTimetableControls.MoveFooter(window, footerY);
            NativeTimetableControls.Move(defaultSource.transform, defaultSource.transform.localPosition.x, footerY);
            RefreshPeriodActions();
        }

        internal static float[] FooterCenters()
        {
            int[] widths = { FooterDropdownWidth, CopyButtonWidth, FooterDropdownWidth,
                ConfirmButtonWidth, ConfirmButtonWidth };
            var centers = new float[widths.Length];
            float left = -EditorWidth / 2f + FooterMargin;
            for (int i = 0; i < widths.Length; i++)
            {
                centers[i] = left + widths[i] / 2f;
                left += widths[i] + FooterGap;
            }
            return centers;
        }

        internal static int VisibleEditorRows(int count)
        {
            return Math.Max(10,Math.Min(VisiblePeriodRows,count));
        }

        private static string GroupCountText(TimetablePage[,] table, Direction direction, int groupIndex)
        {
            int minimum = Int32.MaxValue, maximum = 0;
            for (int day = 0; day < Calendar.DaysPerWeek; day++)
            {
                if (DayGroups[day] != groupIndex) continue;
                try
                {
                    int count = ExpandPageDay(table, direction, day).Length;
                    minimum = Math.Min(minimum, count); maximum = Math.Max(maximum, count);
                }
                catch (ArgumentException) { return "—"; }
            }
            return minimum == maximum ? TimetableText.Trips(maximum) :
                minimum + "–" + TimetableText.Trips(maximum);
        }

        private static bool GroupHasImbalance(TimetablePage[,] table, int groupIndex)
        {
            for (int day = 0; day < Calendar.DaysPerWeek; day++)
            {
                if (DayGroups[day] != groupIndex) continue;
                try
                {
                    int next = Calendar.NextDay(day);
                    if (!Calendar.ValidateOperatingDay(ReadDay(table, Direction.Down, day),
                        ReadDay(table, Direction.Up, day), ReadDay(table, Direction.Down, next),
                        ReadDay(table, Direction.Up, next)).IsBalanced) return true;
                }
                catch (ArgumentException) { }
            }
            return false;
        }

        private void RefreshCounts()
        {
            for (int i = 0; i < directions.Length; i++)
            {
                if (directions[i] == null) continue;
                directions[i].Count.text = (binding.DualDispatch || TimetableText.English ? String.Empty : "班次　") +
                    (legacyMode ? "—" : GroupCountText(pages, (Direction)i, group));
            }
            string downConflict = legacyMode ? String.Empty : GroupConflict(Direction.Down);
            string upConflict = legacyMode || !binding.DualDispatch ? String.Empty : GroupConflict(Direction.Up);
            bool imbalanced = !legacyMode && binding.DualDispatch
                && downConflict.Length == 0 && upConflict.Length == 0 && GroupHasImbalance(pages, group);
            for (int index = 0; index < directions.Length; index++)
            {
                if (directions[index] == null) continue;
                string conflict = index == 0 ? downConflict : upConflict;
                directions[index].Warning.text = conflict.Length != 0 ? conflict : imbalanced ? TimetableText.Local("双向班次未配平！", "Trip counts differ!") : String.Empty;
            }
        }

        private string GroupConflict(Direction direction)
        {
            for (int day = 0; day < Calendar.DaysPerWeek; day++)
            {
                if (DayGroups[day] != group) continue;
                try { ValidatePreviewDay(direction, day, ReadDay(pages, direction, day)); }
                catch (ArgumentException error) { return ShortWarning(error); }
            }
            return String.Empty;
        }

        internal static string ShortWarning(ArgumentException error)
        {
            if (error.Message == TimetableConflict.PreviousDay) return TimetableText.Local("与前日时段重叠！", "Overlaps prior day!");
            if (error.Message == TimetableConflict.FollowingDay) return TimetableText.Local("与次日时段重叠！", "Overlaps next day!");
            if (error.Message == TimetableConflict.SameDay) return TimetableText.Local("当日时段重叠！", "Periods overlap!");
            if (error.Message.Contains("06:00")) return TimetableText.Local("跨日不得超过 06:00", "Ends after 06:00");
            if (error.Message.Contains("班距")) return TimetableText.Local("使用合法的间隔！", "Enter a valid headway!");
            if (error.Message.Contains("开始时间")) return TimetableText.Local("开始时间无效", "Invalid start time");
            if (error.Message.StartsWith("接续后的时段", StringComparison.Ordinal))
                return TimetableText.Local("相邻时段无法接续", "Cannot join periods");
            if (error.Message.Contains("结束时间")) return TimetableText.Local("结束时间无效", "Invalid end time");
            return TimetableText.Local("请检查时段设置", "Check periods");
        }

        internal void SelectPeriod(int direction, int index)
        {
            if (updating || closing || legacyMode || index < 0 || index >= pages[direction, group].Rows.Length) return;
            pages[direction, group].Selected = index;
            RefreshPeriodActions();
        }

        private void RefreshPeriodActions()
        {
            for (int i = 0; i < directions.Length; i++)
            {
                DirectionControls controls = directions[i];
                if (controls == null) continue;
                TimetablePage page = pages[i, group];
                int selected = page.Selected;
                if (controls.Later != null)
                {
                    bool canShift = !legacyMode && page.Rows.Length != 0;
                    controls.Later.Enabled = controls.Later.collider.enabled = canShift;
                    controls.Earlier.Enabled = controls.Earlier.collider.enabled = canShift;
                }
                for (int index = 0; index < page.Rows.Length; index++)
                {
                    PeriodControl row = controls.Rows[index];
                    row.Selection.Selected = row.Selection.Index == selected;
                    row.RefreshAppearance();
                }
                NativeTimetableControls.Enable(controls.Actions[0], !legacyMode && (selected >= 0 || page.Rows.Length == 0)
                    && page.Rows.Length < Calendar.MaxPeriods, false);
                NativeTimetableControls.Enable(controls.Actions[1], !legacyMode && selected >= 0, false);
                NativeTimetableControls.Enable(controls.Actions[2], !legacyMode && selected > 0, false);
                NativeTimetableControls.Enable(controls.Actions[3], !legacyMode && selected >= 0 && selected + 1 < page.Rows.Length, false);
            }
        }

        private void OnBusShift(object value)
        {
            if (closing || updating || legacyMode || removeConfirmation != null || legacyConfirmation != null ||
                templateNameDialog != null || templateEditor != null || searchMenu != null || !(value is int)) return;
            int button = (int)value;
            if (button == 0 || button < -2 || button > 2) return;
            int side = Math.Abs(button) - 1;
            DirectionControls controls = directions[side];
            if (controls == null || pages[side, group].Rows.Length == 0) return;
            CloseTrain();
            controls.Deselect();
            CapturePage();
            try
            {
                pages = ShiftGroup(pages, (Direction)side, group, Math.Sign(button));
            }
            catch (ArgumentException error)
            {
                status.text = error is TimetableConflict ? ShortWarning(error) : TimetableText.OperationError(error.Message);
                return;
            }
            status.text = String.Empty;
            // Only text changes. Keep the pressed native button, selection,
            // live preview and scroll positions intact while it repeats.
            updating = true;
            try
            {
                var shifted = pages[side, group].Rows;
                for (int row = 0; row < shifted.Length; row++)
                {
                    controls.Rows[row].Start.Text = shifted[row].Start;
                    controls.Rows[row].End.Text = shifted[row].End;
                }
            }
            finally { updating = false; }
            RefreshCounts();
            RefreshPreview(false);
        }

        private static TimetablePage[,] ShiftGroup(TimetablePage[,] table, Direction direction, int target, int step)
        {
            if (step != 1 && step != -1) throw new ArgumentOutOfRangeException("step");
            var changed = (TimetablePage[,])table.Clone();
            changed[(int)direction, target] = table[(int)direction, target].Shifted(step);
            // A shared end at midnight may either create an extra departure
            // on the previous day or remove the last one from the shifted day.
            for (int day = 0; day < Calendar.DaysPerWeek; day++)
            {
                int next = Calendar.NextDay(day);
                if (DayGroups[day] != target && DayGroups[next] != target) continue;
                DaySchedule current = ReadDay(changed, direction, day);
                DaySchedule following = ReadDay(changed, direction, next);
                Calendar.ValidateServiceDayChange(current, following);
                Departure[] after = Calendar.ExpandDay(current, following);
                Departure[] before = ExpandPageDay(table, direction, day);
                if (after.Length != before.Length)
                    throw new ArgumentException(TimetableText.Local("整体调时会改变跨日班次数，请先调整相邻日期的时段。",
                        "This shift changes the trip count at midnight. Adjust the adjacent day first."));
            }
            return changed;
        }

        private void OnBusPeriodAction(object value)
        {
            if (closing || legacyMode || removeConfirmation != null) return;
            int action = (int)value;
            CloseTrain();
            CapturePage();
            TimetablePage page = pages[action / 4, group];
            status.text = String.Empty;
            if (action % 4 == 1) { ConfirmRemovePeriod(page); return; }
            try
            {
                page.Edit(action % 4);
                LoadPage(false);
                directions[action / 4].RevealSelection(page);
            }
            catch (ArgumentException error) { status.text = TimetableText.OperationError(error.Message); }
        }

        private void ConfirmRemovePeriod(TimetablePage page)
        {
            if (page.Selected < 0 || binding.ConfirmPrefab == null) return;
            removePage = page;
            removeIndex = page.Selected;
            removeConfirmation = (ConfirmDialog)binding.ConfirmPrefab.CreateInstance();
            removeConfirmation.enabled = false;
            NativeTimetableControls.SetText(removeConfirmation.m_titleLabel, TimetableText.Local("删除时段", "Delete Period"));
            Transform root = removeConfirmation.transform;
            Vector2 screen = NativeTimetableControls.LogicalViewport(root);
            int width = Mathf.Clamp((int)screen.x - 24, 200, TimetableText.English ? 460 : 396);
            int columns = width >= (TimetableText.English ? 395 : 276) ? 4 : 2;
            int buttonRows = 4 / columns;
            Vector2 insets = NativeTimetableControls.FooterInsets(removeConfirmation);
            UILabel body = removeConfirmation.m_textLabel;
            const int bodyInset = 29;
            const int bodyTop = 65;
            const int bodyToButtons = 14;
            const int buttonHeight = 24;
            body.pivot = UIWidget.Pivot.TopLeft;
            body.lineWidth = width - 2 * bodyInset;
            body.multiLine = true;
            string question = BusTimetableConfirmation.RemoveMessage();
            float scale = Mathf.Max(1f, Mathf.Abs(body.transform.localScale.x));
            string text = body.font == null ? question : BusTimetableConfirmation.WrapMessage(question,
                (body.lineWidth - 3) / scale, delegate(string line) { return body.font.CalculatePrintedSize(line, false).x; });
            NativeTimetableControls.SetText(body, text);
            int lines = text.Split('\n').Length;
            float measuredHeight = body.font == null ? 0 : body.font.CalculatePrintedSize(text, false).y * scale;
            float textHeight = Mathf.Max(measuredHeight, lines * scale);
            int footerHeight = buttonHeight * buttonRows + FooterGap * (buttonRows - 1);
            int height = Mathf.CeilToInt(bodyTop + textHeight + bodyToButtons + footerHeight + insets.y);
            NativeTimetableControls.ResizeDialog(removeConfirmation, removeConfirmation.m_titleLabel, width, height);
            NativeTimetableControls.Move(body.transform, -width / 2f + bodyInset, height / 2f - bodyTop);
            foreach (Transform child in root)
            {
                Button button = (Button)child.GetComponent(typeof(Button));
                if (button == null || child.name == "Cover") continue;
                if (child.name == "Close Button")
                {
                    button.m_target = gameObject;
                    button.m_event = "OnBusRemoveCancel";
                }
                else child.gameObject.SetActive(false);
            }
            string[] choices = { TimetableText.Local("不补足", "Leave Gap"), TimetableText.Local("前一时段", "Extend Previous"), TimetableText.Local("后一时段", "Extend Next"), TimetableText.Local("取消", "Cancel") };
            int buttonWidth = Mathf.FloorToInt((width - 2 * insets.x - (columns - 1) * FooterGap) / columns);
            for (int i = 0; i < choices.Length; i++)
            {
                float x = -width / 2f + insets.x + buttonWidth / 2f + (i % columns) * (buttonWidth + FooterGap);
                float y = -height / 2f + insets.y + buttonHeight / 2f + (buttonRows - 1 - i / columns) * (buttonHeight + FooterGap);
                Button button = NativeTimetableControls.Push(prefab, root, x, y, buttonWidth,
                    choices[i], gameObject, "OnBusRemoveChoice", i);
                if ((i == 1 || i == 2) && !page.CanFill(removeIndex, i == 1 ? -1 : 1))
                    NativeTimetableControls.Enable(button, false, false);
            }
            NativeTimetableControls.PrioritizeDialogHits(root);
        }

        private void OnBusRemoveCancel() { OnBusRemoveChoice(3); }

        private void OnBusRemoveChoice(object value)
        {
            if (removeConfirmation == null) return;
            removeConfirmation.gameObject.SetActive(false);
            Object.Destroy(removeConfirmation.gameObject);
            removeConfirmation = null;
            TimetablePage page = removePage;
            removePage = null;
            int choice = (int)value;
            if (closing || choice == 3) return;
            try
            {
                page.Selected = removeIndex;
                page.Remove(choice);
                LoadPage(false);
            }
            catch (ArgumentException error) { status.text = TimetableText.OperationError(error.Message); }
        }

        private void RefreshButtons()
        {
            bool editable = !legacyMode;
            Checkbox nativeTab = ((TimetableItem)prefab.m_timetablesGrid.m_prefab.GetComponent(typeof(TimetableItem))).m_checkbox;
            for (int i = 0; i < groupButtons.Length; i++)
                NativeTimetableControls.SetDayTab(groupButtons[i], nativeTab, editable, i == group);
            foreach (DirectionControls controls in directions)
                if (controls != null) controls.Enable(editable);
            legacyButton.gameObject.SetActive(binding.OpenLegacy != null);
            defaultButton.gameObject.SetActive(false);
            defaultSource.gameObject.SetActive(!binding.EditingTemplate);
            copyButton.gameObject.SetActive(true);
            copySource.gameObject.SetActive(true);
            previewButton.gameObject.SetActive(editable);
            NativeTimetableControls.Enable(defaultSource, editable);
            bool canCopy = editable && copySource.m_options.Length > 0;
            NativeTimetableControls.Enable(copyButton, canCopy, false);
            NativeTimetableControls.Enable(copySource, canCopy);
            NativeTimetableControls.Enable(applyButton, binding.Apply != null, false);
        }

        private void OnBusGroup(object clicked)
        {
            int selection = (int)clicked;
            if (legacyMode || removeConfirmation != null || group == selection) return;
            CloseTrain();
            CapturePage();
            status.text = String.Empty;
            group = selection;
            LoadPage(true);
        }

        private void OnBusLegacy()
        {
            if (closing || legacyConfirmation != null || binding.ConfirmPrefab == null) return;
            legacyConfirmation = (ConfirmDialog)binding.ConfirmPrefab.CreateInstance(gameObject, "ok=OnBusConfirmLegacy");
            var caption = (BusTimetableConfirmation)legacyConfirmation.gameObject.AddComponent(typeof(BusTimetableConfirmation));
            caption.Dialog = legacyConfirmation;
        }

        private void OnBusConfirmLegacy()
        {
            if (closing || binding.OpenLegacy == null) return;
            CloseTrain();
            CapturePage();
            try { binding.OpenLegacy(); ClosePreview(); }
            catch (ArgumentException error) { status.text = TimetableText.OperationError(error.Message); }
        }

        internal void ShowNew(BusTimetableCopySource source)
        {
            legacyMode = false;
            if (source != null) pages = CreatePages(source.Down, source.Up);
            gameObject.SetActive(true);
            LoadPage(false);
            Focus();
        }

        internal DaySchedule[] ReadDownwardDraft()
        {
            CapturePage();
            var down = new DaySchedule[7];
            for (int day = 0; day < down.Length; day++)
                down[day] = ReadDay(pages, Direction.Down, day);
            for (int day = 0; day < down.Length; day++) Calendar.ExpandDay(down[day], down[Calendar.NextDay(day)]);
            return down;
        }

        internal void OnBusRow(bool stopped)
        {
            if (updating || legacyMode) return;
            DraftChanged();
            foreach (DirectionControls controls in directions)
                if (controls != null) controls.Enable(true);
        }

        internal void SelectFleet(int directionIndex, int periodIndex, int option)
        {
            if (updating || closing || legacyMode) return;
            SelectPeriod(directionIndex, periodIndex);
            PeriodControl control = directions[directionIndex].Rows[periodIndex];
            TimetableRowDraft draft = pages[directionIndex, group].Rows[periodIndex];
            if (option < 4)
            {
                draft.SetVehiclePreference(option, 0);
                control.RefreshPreference(draft, binding.AllowCustomTrain);
                DraftChanged();
                return;
            }

            control.RefreshPreference(draft, binding.AllowCustomTrain);
            if (option != 4 || !binding.AllowCustomTrain || prefab.m_customizeDialog == null) return;
            if (trainPopup != null)
            {
                trainPopup.BringToFront(false);
                return;
            }
            DraftChanged();
            customTrainDraft = draft;
            customTrainControl = control;
            trainPopup = prefab.m_customizeDialog.CreateInstance(window,
                draft.TrainConfiguration == 0 ? 3833u : draft.TrainConfiguration);
        }

        public static bool TryAcceptNativeTrain(TimetableDialog window, uint configuration)
        {
            var editor = (BusTimetableWindow)window.GetComponent(typeof(BusTimetableWindow));
            if (editor == null) return false;
            editor.CompleteTrain(configuration);
            return true;
        }

        public static bool TryCancelNativeTrain(TimetableDialog window)
        {
            var editor = (BusTimetableWindow)window.GetComponent(typeof(BusTimetableWindow));
            if (editor == null) return false;
            editor.CompleteTrain(0);
            return true;
        }

        private void CompleteTrain(uint configuration)
        {
            if (customTrainDraft != null && configuration != 0)
            {
                customTrainDraft.SetVehiclePreference(4, configuration);
                customTrainControl.RefreshPreference(customTrainDraft, binding.AllowCustomTrain);
                DraftChanged();
            }
            customTrainDraft = null;
            customTrainControl = null;
            trainPopup = null;
        }

        private void CloseTrain()
        {
            if (trainPopup != null)
            {
                trainPopup.gameObject.SetActive(false);
                Object.Destroy(trainPopup.gameObject);
            }
            CompleteTrain(0);
        }

        internal void DraftChanged()
        {
            if (updating || status == null) return;
            status.text = String.Empty;
            CapturePage();
            RefreshCounts();
            LayoutPeriods();
            RefreshPreview(false);
        }

        internal void BoundaryChanged(BusTimetablePeriodInput selection, int field, string previousText)
        {
            if (updating || selection == null || closing || legacyMode) return;
            CapturePage();
            TimetablePage page = pages[selection.Direction, group];
            try
            {
                int neighbour = page.ConnectBoundary(selection.Index, field, previousText);
                if (neighbour >= 0)
                {
                    updating = true;
                    try { directions[selection.Direction].Rows[neighbour].Load(page.Rows[neighbour], binding.AllowCustomTrain); }
                    finally { updating = false; }
                }
                DraftChanged();
            }
            catch (ArgumentException error) { status.text = TimetableText.OperationError(error.Message); }
        }

        internal int IntervalDuration(BusTimetablePeriodInput selection)
        {
            PeriodControl row = directions[selection.Direction].Rows[selection.Index];
            int start, end;
            if (!TimetableValue.TryRead(row.Start.Text, TimetableValue.Start, out start)
                || !TimetableValue.TryRead(row.End.Text, TimetableValue.End, out end)) return Calendar.MinutesPerDay;
            if (end < start) end += Calendar.MinutesPerDay;
            return end - start;
        }

        private void OnBusClose() { Close(); }

        private static DaySchedule ReadDay(TimetablePage[,] table, Direction direction, int operatingDay)
        {
            return table[(int)direction, DayGroups[operatingDay]].Read(direction, operatingDay);
        }

        private static Departure[] ExpandPageDay(TimetablePage[,] table, Direction direction, int operatingDay)
        {
            return Calendar.ExpandDay(ReadDay(table, direction, operatingDay),
                ReadDay(table, direction, Calendar.NextDay(operatingDay)));
        }

        private static string BalanceMessage(int operatingDay, DaySchedule down, DaySchedule up,
            DaySchedule nextDown, DaySchedule nextUp)
        {
            BalanceResult result = Calendar.ValidateOperatingDay(down, up, nextDown, nextUp);
            if (result.IsBalanced) return String.Empty;
            return String.Format("{0}：下行 {1} 班，上行 {2} 班，相差 {3} 班",
                DayNames[operatingDay], result.DownCount, result.UpCount, Math.Abs(result.Difference));
        }

        private void OnBusPreview()
        {
            if (legacyMode) return;
            CapturePage();
            RefreshPreview(true);
        }

        private void RefreshPreview(bool open)
        {
            if ((!open && preview == null) || closing || legacyMode) return;
            try
            {
                int day = GroupDays[group];
                errorDirection = 0;
                DaySchedule down = ReadDay(pages, Direction.Down, day);
                ValidatePreviewDay(Direction.Down, day, down);
                int next = Calendar.NextDay(day);
                DaySchedule nextDown = ReadDay(pages, Direction.Down, next);
                Departure[] downDepartures = PreviewDepartures(Direction.Down, day, down, nextDown);
                Departure[] upDepartures = null;
                status.text = String.Empty;
                if (binding.DualDispatch)
                {
                    errorDirection = 1;
                    DaySchedule up = ReadDay(pages, Direction.Up, day);
                    ValidatePreviewDay(Direction.Up, day, up);
                    DaySchedule nextUp = ReadDay(pages, Direction.Up, next);
                    upDepartures = PreviewDepartures(Direction.Up, day, up, nextUp);
                }
                string label = TimetableText.Group(group);
                if (group == 0)
                    label = SameWeekdayDepartures(downDepartures, upDepartures) ? label : TimetableText.Local("周一（周一至周四预览）", "Mon (Mon–Thu preview)");
                string displayName = binding.EditingTemplate ? templateNameText : binding.LineName;
                string title = BusTimetablePreview.BuildTitle(displayName, label);
                if (preview == null)
                {
                    preview = BusTimetablePreview.Open(prefab, transform, title, EditorWidth, editorHeight, downDepartures, upDepartures);
                    preview.Editor = this;
                    Transform cover = transform.Find("Cover");
                    if (cover != null && cover.gameObject.activeSelf)
                    {
                        previewEditorCover = cover.gameObject;
                        previewEditorCover.SetActive(false);
                    }
                }
                else
                {
                    preview.ShowSchedule(title, downDepartures, upDepartures);
                    preview.PlaceBesideEditor(EditorWidth, editorHeight);
                }
                if (open) preview.Focus();
            }
            catch (ArgumentException error)
            {
                directions[errorDirection].Warning.text = ShortWarning(error);
                if (preview != null) preview.ShowError(ShortWarning(error));
            }
        }

        private void ValidatePreviewDay(Direction direction, int day, DaySchedule current)
        {
            int previous = (day + Calendar.DaysPerWeek - 1) % Calendar.DaysPerWeek;
            int next = (day + 1) % Calendar.DaysPerWeek;
            DaySchedule nextDay = ReadDay(pages, direction, next);
            Calendar.ExpandDay(current, nextDay);
            Calendar.ValidateServiceDayChange(ReadDay(pages, direction, previous), current);
            try { Calendar.ValidateServiceDayChange(current, nextDay); }
            catch (TimetableConflict error)
            {
                if (error.Message == TimetableConflict.PreviousDay) throw new TimetableConflict(TimetableConflict.FollowingDay);
                throw;
            }
        }

        private Departure[] PreviewDepartures(Direction direction, int day, DaySchedule current, DaySchedule next)
        {
            int previous = (day + Calendar.DaysPerWeek - 1) % Calendar.DaysPerWeek;
            return BusTimetablePreview.OrderByDisplayDate(ReadDay(pages, direction, previous), current, next);
        }

        private bool SameWeekdayDepartures(Departure[] down, Departure[] up)
        {
            for (int day = 2; day <= 4; day++)
            {
                int next = Calendar.NextDay(day);
                if (!SameDepartureTimes(down, PreviewDepartures(Direction.Down, day,
                    ReadDay(pages, Direction.Down, day), ReadDay(pages, Direction.Down, next)))) return false;
                if (up != null && !SameDepartureTimes(up, PreviewDepartures(Direction.Up, day,
                    ReadDay(pages, Direction.Up, day), ReadDay(pages, Direction.Up, next)))) return false;
            }
            return true;
        }

        private static bool SameDepartureTimes(Departure[] first, Departure[] second)
        {
            if (first.Length != second.Length) return false;
            for (int index = 0; index < first.Length; index++)
                if (first[index].Ticks != second[index].Ticks) return false;
            return true;
        }

        private BusTimetableDraft MakeDraft(TimetablePage[,] table, bool useLegacy)
        {
            return BuildDraft(table, useLegacy, true);
        }

        private BusTimetableDraft BuildDraft(TimetablePage[,] table, bool useLegacy, bool validate)
        {
            var down = new DaySchedule[7];
            var up = new DaySchedule[7];
            for (int operatingDay = 0; operatingDay < 7; operatingDay++)
            {
                validationGroup = DayGroups[operatingDay];
                errorDirection = 0;
                down[operatingDay] = useLegacy
                    ? new DaySchedule(Direction.Down, operatingDay, DayPeriods(binding.Down, operatingDay))
                    : ReadDay(table, Direction.Down, operatingDay);
                errorDirection = binding.DualDispatch ? 1 : 0;
                up[operatingDay] = binding.EditingTemplate && !binding.DualDispatch
                    ? new DaySchedule(Direction.Up, operatingDay, new ServicePeriod[0])
                    : useLegacy || !binding.DualDispatch
                    ? new DaySchedule(Direction.Up, operatingDay, DayPeriods(binding.Up, operatingDay))
                    : ReadDay(table, Direction.Up, operatingDay);
            }
            if (!useLegacy && validate)
            {
                for (int day = 0; day < down.Length; day++)
                {
                    validationGroup = DayGroups[day];
                    int next = Calendar.NextDay(day);
                    errorDirection = 0;
                    Calendar.ValidateServiceDayChange(down[day], down[next]);
                    Calendar.ExpandDay(down[day], down[next]);
                    if (!binding.DualDispatch) continue;
                    errorDirection = 1;
                    Calendar.ValidateServiceDayChange(up[day], up[next]);
                    Calendar.ExpandDay(up[day], up[next]);
                    string balance = BalanceMessage(day, down[day], up[day], down[next], up[next]);
                    if (balance.Length != 0) throw new ArgumentException(balance);
                }
            }
            return new BusTimetableDraft(binding.DualDispatch, useLegacy, binding.SecondaryDepotIndex, down, up);
        }

        private void OnBusApply()
        {
            if (closing || binding.Apply == null) return;
            if (templateNameDialog != null) return;
            if (trainPopup != null) return;
            CapturePage();
            validationGroup = group;
            errorDirection = 0;
            try
            {
                BusTimetableDraft draft = MakeDraft(pages, legacyMode);
                if (!legacyMode) draft = TrimForSave(draft);
                string error = binding.Apply(draft);
                if (String.IsNullOrEmpty(error)) Close();
                else status.text = TimetableText.OperationError(error);
            }
            catch (ArgumentException error)
            {
                if (validationGroup != group) OnBusGroup(validationGroup);
                RefreshCounts();
                if (directions[errorDirection].Warning.text.Length == 0)
                    directions[errorDirection].Warning.text = ShortWarning(error);
            }
        }

        private static BusTimetableDraft TrimForSave(BusTimetableDraft draft)
        {
            var down = new DaySchedule[Calendar.DaysPerWeek];
            var up = new DaySchedule[Calendar.DaysPerWeek];
            for (int day = 0; day < down.Length; day++)
            {
                int next = Calendar.NextDay(day);
                down[day] = Calendar.TrimUnusedEnds(draft.GetDay(Direction.Down, day), draft.GetDay(Direction.Down, next));
                up[day] = draft.DualDispatch
                    ? Calendar.TrimUnusedEnds(draft.GetDay(Direction.Up, day), draft.GetDay(Direction.Up, next))
                    : draft.GetDay(Direction.Up, day);
            }
            return new BusTimetableDraft(draft.DualDispatch, false, draft.SecondaryDepotIndex, down, up);
        }

        internal static int DefaultSelectionIndex(string[] names, string selectedName)
        {
            return Math.Max(0, Array.IndexOf(names, selectedName));
        }

        private void RefreshTemplateChoices(string selectedName)
        {
            string[] names = binding.ReadTemplateNames == null ? null : binding.ReadTemplateNames();
            defaultSource.m_options = DefaultMenuOptions(names);
            defaultSource.SetValue(DefaultSelectionIndex(defaultSource.m_options, selectedName));
            selectedDefaultName = defaultSource.m_options[defaultSource.m_selected];
            NativeTimetableControls.SetText(defaultSource.m_label, TimetableText.Local("载入默认", "Load Preset"));
        }

        internal static string[] DefaultMenuOptions(string[] names)
        {
            var options = new string[3 + (names == null ? 0 : names.Length)];
            options[0] = TimetableText.Local("均衡", "Balanced");
            options[1] = TimetableText.Local("大客流", "High demand");
            if (names != null) Array.Copy(names, 0, options, 2, names.Length);
            options[options.Length - 1] = TimetableText.Local("+ 创建时刻表", "+ New Preset");
            return options;
        }

        internal static bool TemplateHasUp(BusTimetableCopySource source)
        {
            if (source.Up != null)
                foreach (ServicePeriod[] periods in source.Up)
                    if (periods != null && periods.Length != 0) return true;
            return false;
        }

        internal static BusTimetableCopySource ResolveDefaultTemplate(string name, BusTimetableReadTemplate read, bool dual)
        {
            name = TimetableText.PresetKey(name);
            BusTimetableCopySource source = read == null ? null : read(name);
            if (source == null && (name == "均衡" || name == "大客流"))
            {
                var week = new ServicePeriod[Calendar.DaysPerWeek][];
                for (int day = 0; day < week.Length; day++)
                    week[day] = Calendar.CreateOperatingDefaults(day, name == "大客流");
                source = new BusTimetableCopySource { Down = week };
            }
            if (source == null) throw new ArgumentException("该默认时刻表已不可用。");
            if (dual && !TemplateHasUp(source))
                return new BusTimetableCopySource { Down = source.Down, Up = source.Down };
            return source;
        }

        private void OnBusNameTemplate()
        {
            if (closing || !binding.EditingTemplate || templateNameDialog != null) return;
            if (binding.NameDialogPrefab == null)
            {
                status.text=TimetableText.Local("无法读取原生命名对话框。", "Rename dialog unavailable.");
                return;
            }
            string name=templateNameText ?? String.Empty;
            string titleParameter=name.Length==0 ? TimetableText.Local("默认时刻表", "Timetable Preset") : name;
            templateNameDialog=(InputDialog)binding.NameDialogPrefab.CreateInstance(gameObject,
                "ok=OnBusTemplateNameOK,title-parameter="+titleParameter.Replace(',', '<')+
                ",title=editnamepattern,max-length=6,input="+name.Replace(',', '<'));
        }

        private void OnBusTemplateNameOK(string value)
        {
            if (closing || templateNameDialog == null) return;
            string name=(value ?? String.Empty).Trim();
            if(!ValidTemplateName(name))
            {
                templateNameDialog.m_cancelOK=true;
                status.text=TimetableText.Local("请输入一至六个字的模板名称。", "Use 1–6 characters for the preset name.");
                return;
            }
            templateNameText=name;
            NativeTimetableControls.SetText(window.m_titleLabel,EditorTitle(binding,name));
            status.text=String.Empty;
            templateNameDialog=null;
        }

        internal static string EditorTitle(BusTimetableBinding source,string name)
        {
            return source.EditingTemplate ? TimetableText.Local("默认时刻表：", "Timetable Preset: ")+(name ?? String.Empty)
                : TimetableText.Local("时刻表：", "Timetable: ")+(source.LineName ?? String.Empty);
        }

        internal static bool ValidTemplateName(string name)
        {
            if (String.IsNullOrEmpty(name)) return false;
            return StringInfo.ParseCombiningCharacters(name).Length <= 6;
        }

        private void OnBusCreateTemplate()
        {
            if (closing || legacyMode || binding.SaveTemplate == null) return;
            if (templateEditor != null)
            {
                templateEditor.Focus();
                return;
            }
            try
            {
                CapturePage();
                OpenTemplateEditor(CreateTemplateDefaults(binding.DualDispatch), null);
            }
            catch (ArgumentException error) { status.text = TimetableText.OperationError(error.Message); }
        }

        internal static BusTimetableCopySource CreateTemplateDefaults(bool dual)
        {
            var down=new ServicePeriod[Calendar.DaysPerWeek][];
            var up=dual ? new ServicePeriod[Calendar.DaysPerWeek][] : null;
            for(int day=0;day<down.Length;day++)
            {
                down[day]=Calendar.CreateOperatingDefaults(day,false);
                if(dual) up[day]=(ServicePeriod[])down[day].Clone();
            }
            return new BusTimetableCopySource { Down=down,Up=up };
        }

        private void OpenTemplateEditor(BusTimetableCopySource source, string name)
        {
            if (templateEditor != null) { templateEditor.Focus(); return; }
                templateEditor = Open(prefab, new BusTimetableBinding {
                    LineName = String.IsNullOrEmpty(name) ? TimetableText.Local("创建默认时刻表", "New Timetable Preset") : name,
                    TemplateName = name,
                    NameDialogPrefab = binding.NameDialogPrefab,
                    PeriodIcons = binding.PeriodIcons,
                    DualDispatch = TemplateHasUp(source),
                    AllowCustomTrain = binding.AllowCustomTrain,
                    IsCurrent = binding.IsCurrent,
                    EditingTemplate = true,
                    CopySourceNames = binding.CopySourceNames,
                    CopySourceNumbers = binding.CopySourceNumbers,
                    ReadCopySource = binding.ReadCopySource,
                    Down = source.Down,
                    Up = source.Up,
                    Closed = delegate {
                        templateEditor = null;
                        if (this == null || closing) return;
                        if (binding.IsCurrent != null && !binding.IsCurrent()) { Close(); return; }
                        gameObject.SetActive(true);
                        Focus();
                    },
                    Apply = delegate(BusTimetableDraft template)
                    {
                        string savedName = (templateEditor.templateNameText ?? String.Empty).Trim();
                        if (!ValidTemplateName(TimetableText.PresetKey(savedName))) return TimetableText.Local("请输入一至六个字的模板名称。", "Use 1–6 characters for the preset name.");
                        string selectedName = defaultSource.m_options[defaultSource.m_selected];
                        string error = binding.SaveTemplate(TimetableText.PresetKey(savedName), template);
                        if (String.IsNullOrEmpty(error)) RefreshTemplateChoices(selectedName);
                        return error;
                    }
                });
            ClosePreview();
            gameObject.SetActive(false);
        }

        private void OnBusDefaultSelected(object value)
        {
            int selected = defaultSource.m_selected;
            if (selected == defaultSource.m_options.Length - 1)
            {
                defaultSource.SetValue(DefaultSelectionIndex(defaultSource.m_options, selectedDefaultName));
                NativeTimetableControls.SetText(defaultSource.m_label, TimetableText.Local("载入默认", "Load Preset"));
                OnBusCreateTemplate();
                return;
            }
            OnBusDefault();
            defaultSource.SetValue(DefaultSelectionIndex(defaultSource.m_options, selectedDefaultName));
            NativeTimetableControls.SetText(defaultSource.m_label, TimetableText.Local("载入默认", "Load Preset"));
        }

        internal void EditDefaultTemplate(int selected)
        {
            if (closing || legacyMode || binding.SaveTemplate == null || selected < 0 || selected >= defaultSource.m_options.Length - 1) return;
            try
            {
                string name = defaultSource.m_options[selected];
                OpenTemplateEditor(ResolveDefaultTemplate(name, binding.ReadTemplate, binding.DualDispatch), name);
            }
            catch (ArgumentException error) { status.text = TimetableText.OperationError(error.Message); }
        }

        private void OnBusDefault()
        {
            if (legacyMode) return;
            try
            {
                BusTimetableCopySource defaults = ResolveDefaultTemplate(defaultSource.m_options[defaultSource.m_selected],
                    binding.ReadTemplate, binding.DualDispatch);
                ReplaceDraft(defaults, false);
                selectedDefaultName = defaultSource.m_options[defaultSource.m_selected];
            }
            catch (ArgumentException error) { status.text = TimetableText.OperationError(error.Message); }
        }

        private void OnBusCopy()
        {
            if (closing || legacyMode || removeConfirmation != null || copySource.m_options.Length == 0) return;
            try
            {
                int selected = copySource.m_selected;
                if (selected < 0 || selected >= copySource.m_options.Length) return;
                int own = OwnCopyCount(binding);
                if (selected < own)
                {
                    CloseTrain();
                    CapturePage();
                    pages = selected < GroupDays.Length
                        ? CopyOwnGroup(pages, selected, group)
                        : CopyOwnDirection(pages, selected == GroupDays.Length ? Direction.Up : Direction.Down, group);
                    status.text = String.Empty;
                    LoadPage(true);
                    return;
                }
                BusTimetableCopySource source = binding.ReadCopySource == null ? null : binding.ReadCopySource(selected - own);
                if (source == null) throw new ArgumentException("来源线路的班表已不可用。");
                if (binding.DualDispatch && source.Up == null)
                    source = new BusTimetableCopySource { Down = source.Down, Up = source.Down };
                ReplaceDraft(source, true);
            }
            catch (ArgumentException error) { status.text = TimetableText.OperationError(error.Message); }
        }

        private void OnBusCopyMenu()
        {
            OpenSearchMenu(copySource, false);
        }

        private void OnBusDefaultMenu()
        {
            OpenSearchMenu(defaultSource, true);
        }

        private void BindMenuArrow(DropdownBox dropdown, string action)
        {
            var arrow = (Button)dropdown.transform.Find("Down Button").GetComponent(typeof(Button));
            arrow.m_target = gameObject;
            arrow.m_event = action;
            arrow.m_object = null;
            arrow.m_parameter = String.Empty;
        }

        private void OpenSearchMenu(DropdownBox source, bool defaults)
        {
            bool same = searchMenu != null && searchMenu.Defaults == defaults;
            CloseCopyMenu();
            if (same || legacyMode || source.m_options.Length == 0) return;
            var field = defaults ? defaultSearchField : copySearchField;
            searchMenu = BusTimetableSearchMenu.Open(prefab, transform, field, binding, source.m_options, this, defaults);
            field.FocusSearch();
        }

        internal void PressSearchField(bool defaults)
        {
            if (searchMenu != null && searchMenu.Defaults == defaults)
            {
                (defaults ? defaultSearchField : copySearchField).QueueFocus();
                return;
            }
            OpenSearchMenu(defaults ? defaultSource : copySource, defaults);
        }

        internal void UpdateSearchField(BusTimetableSearchField field, string text)
        {
            if (searchMenu != null && searchMenu.Owns(field)) searchMenu.SetFilter(text);
        }

        internal void ChooseSearchOption(int index, bool defaults, bool edit)
        {
            CloseCopyMenu();
            if (!defaults)
            {
                if (closing || index < 0 || index >= copySource.m_options.Length) return;
                copySource.SetValue(index);
                // A direction entry is a one-click action. Dates and routes retain
                // the native selection followed by the Copy From button.
                if (index >= GroupDays.Length && index < OwnCopyCount(binding)) OnBusCopy();
                return;
            }
            if (edit) { EditDefaultTemplate(index); return; }
            defaultSource.SetValue(index);
            OnBusDefaultSelected(null);
        }

        private void CloseCopyMenu()
        {
            if (searchMenu == null) return;
            searchMenu.Close();
            searchMenu = null;
        }

        internal void SearchMenuClosed(BusTimetableSearchMenu closed)
        {
            if (searchMenu == closed) searchMenu = null;
        }

        internal static int OwnCopyCount(BusTimetableBinding source)
        {
            return GroupDays.Length + (source.DualDispatch ? 2 : 0);
        }

        internal static string[] CopyLabels(BusTimetableBinding source)
        {
            string[] lines = source.CopySourceNames ?? new string[0];
            int own = OwnCopyCount(source);
            var labels = new string[own + lines.Length];
            for (int i = 0; i < GroupDays.Length; i++) labels[i] = TimetableText.English ? TimetableText.Group(i) + " timetable" : TimetableText.Group(i) + "时刻表";
            if (source.DualDispatch)
            {
                labels[GroupDays.Length] = TimetableText.Local("上行时刻表", "Inbound timetable");
                labels[GroupDays.Length + 1] = TimetableText.Local("下行时刻表", "Outbound timetable");
            }
            Array.Copy(lines, 0, labels, own, lines.Length);
            return labels;
        }

        private static TimetablePage[,] CopyOwnDirection(TimetablePage[,] table, Direction source, int targetGroup)
        {
            var copy = new ServicePeriod[Calendar.DaysPerWeek][];
            // Capture each day separately. A Mon-Thu group can have different
            // seconds, vehicle preferences and exceptions on each operating day.
            for (int day = 0; day < copy.Length; day++)
                if (DayGroups[day] == targetGroup)
                    copy[day] = table[(int)source, targetGroup].Read(source, day).Periods;
            var updated = (TimetablePage[,])table.Clone();
            Direction target = source == Direction.Up ? Direction.Down : Direction.Up;
            updated[(int)target, targetGroup] = new TimetablePage(copy, targetGroup);
            return updated;
        }

        private static TimetablePage[,] CopyOwnGroup(TimetablePage[,] table, int source, int target)
        {
            if (source == target) return table;
            var updated = (TimetablePage[,])table.Clone();
            for (int direction = 0; direction < 2; direction++)
            {
                var copy = new ServicePeriod[Calendar.DaysPerWeek][];
                for (int day = 0; day < copy.Length; day++)
                    if (DayGroups[day] == target) copy[day] = table[direction, source].Read(
                        (Direction)direction, GroupDays[source]).Periods;
                updated[direction, target] = new TimetablePage(copy, target);
            }
            return updated;
        }

        private void ReplaceDraft(BusTimetableCopySource source, bool copied)
        {
            CloseTrain();
            TimetablePage[,] imported = CreatePages(source.Down, source.Up);
            if (copied)
            {
                CapturePage();
                var updated = (TimetablePage[,])pages.Clone();
                updated[0, group] = imported[0, group];
                updated[1, group] = imported[1, group];
                imported = updated;
            }
            if (!copied) MakeDraft(imported, false);
            pages = imported;
            status.text = String.Empty;
            LoadPage(true);
        }

        private sealed class DirectionControls
        {
            internal readonly PeriodControl[] Rows = new PeriodControl[Calendar.MaxPeriods];
            internal GameObject[] Cells;
            internal Transform Extent;
            internal int Built;
            internal GameObject Root;

            internal UILabel Count;
            internal UILabel Warning;
            internal UILabel ShiftCaption;
            internal RepeatingButton Earlier, Later;
            internal float CountX;
            internal ScrollBar Scroll;
            private int lastVisibleFirst = -1;
            private int lastVisibleCount = -1;
            internal readonly Button[] Actions = new Button[4];

            internal void Capture(TimetablePage page)
            {
                for (int i = 0; i < page.Rows.Length; i++) Rows[i].Capture(page.Rows[i]);
            }

            internal void Load(TimetablePage page, bool resetScroll, bool allowCustomTrain)
            {
                NativeTimetableControls.ResizeScrollContent(Scroll, VisiblePeriodRows * PeriodHeight,
                    Math.Max(VisiblePeriodRows, page.Rows.Length) * PeriodHeight, resetScroll);
                for (int i = 0; i < page.Rows.Length; i++)
                {
                    Rows[i].Load(page.Rows[i], allowCustomTrain);
                    Rows[i].Enable(true);
                }
                RefreshVisible(page);
            }

            private int FirstVisible(TimetablePage page)
            {
                int overflow = Math.Max(0, page.Rows.Length - VisiblePeriodRows);
                if (overflow == 0) return 0;
                float offset = Extent.localPosition.y;
                return Math.Max(0, Math.Min(overflow, (int)((offset + overflow * PeriodHeight / 2f) / PeriodHeight + 0.01f)));
            }

            internal void RevealSelection(TimetablePage page)
            {
                int overflow = page.Rows.Length - VisiblePeriodRows;
                if (overflow <= 0 || page.Selected < 0) return;
                int first = FirstVisible(page);
                if (page.Selected < first) first = page.Selected;
                else if (page.Selected >= first + VisiblePeriodRows) first = page.Selected - VisiblePeriodRows + 1;
                else return;
                Scroll.SetScrollPos(first * PeriodHeight);
                RefreshVisible(page);
            }

            internal void RefreshVisible(TimetablePage page)
            {
                int first = FirstVisible(page);
                if (first == lastVisibleFirst && page.Rows.Length == lastVisibleCount) return;
                lastVisibleFirst = first;
                lastVisibleCount = page.Rows.Length;
                bool scrolling = page.Rows.Length > VisiblePeriodRows;
                Scroll.gameObject.SetActive(scrolling);
                Scroll.m_scrollArea.collider.enabled = scrolling;
                for (int i = 0; i < Built; i++)
                {
                    PeriodControl row = Rows[i];
                    bool visible = i >= first && i < first + VisiblePeriodRows && i < page.Rows.Length;
                    if (row.Background.gameObject.activeSelf != visible)
                    {
                        if (!visible) row.Deselect();
                        row.Background.gameObject.SetActive(visible);
                    }
                    if (visible) NativeTimetableControls.Move(row.Background.transform, scrolling ? -5 : 0,
                        -(i - first) * PeriodHeight);
                }
            }

            internal void Deselect()
            {
                foreach (PeriodControl row in Rows)
                    if (row != null) row.Deselect();
            }

            internal void Enable(bool enabled)
            {
                for (int i = 0; i < Built; i++) Rows[i].Enable(enabled);
            }
        }

        private sealed class PeriodControl
        {
            private static readonly Color StoppedTextColor = new Color(0.62f, 0.62f, 0.62f, 1f);
            internal TimetableHour Background;
            internal UILabel StopLabel;
            internal TimetableValueInput Start;
            internal TimetableValueInput End;
            internal TimetableValueInput Interval;
            internal Checkbox Stopped;
            internal DropdownBox Preference;
            internal BusTimetablePeriodInput Selection;

            internal void Capture(TimetableRowDraft row)
            {
                row.Start = Start.Text;
                row.End = End.Text;
                row.Interval = Interval.Text;
                row.Stopped = Stopped.isChecked;
            }

            internal void Load(TimetableRowDraft row, bool allowCustomTrain)
            {
                Deselect();
                Start.Text = row.Start;
                End.Text = row.End;
                Interval.Text = row.Interval;
                Stopped.ForceChecked(row.Stopped);
                RefreshPreference(row, allowCustomTrain);
            }

            internal void RefreshPreference(TimetableRowDraft row, bool allowCustomTrain)
            {
                NativeTimetableControls.HighlightPreference(Preference, row.PreferSize, allowCustomTrain);
            }

            internal void Deselect()
            {
                Start.Deselect();
                End.Deselect();
                Interval.Deselect();
                if (Preference.m_listObject != null)
                {
                    Object.Destroy(Preference.m_listObject.gameObject);
                    Preference.m_listObject = null;
                }
            }

            internal void RefreshAppearance()
            {
                NativeTimetableControls.PeriodAppearance(Background, !Stopped.isChecked);
                if (Selection.Selected) Background.m_background.color = new Color(0.24f, 0.4f, 0.56f, 0.75f);
            }

            internal void Enable(bool enabled)
            {
                RefreshAppearance();
                bool stopped = Stopped.isChecked;
                Start.Enable(enabled);
                End.Enable(enabled);
                Interval.Enable(enabled && !stopped);
                NativeTimetableControls.Enable(Preference, enabled && !stopped);
                NativeTimetableControls.Enable(Stopped, enabled);
                StopLabel.color = enabled && !stopped ? Color.white : StoppedTextColor;
                if (stopped)
                {
                    // Keep the time boundaries editable while the period is stopped.
                    Start.SetTextColor(StoppedTextColor);
                    End.SetTextColor(StoppedTextColor);
                    Interval.SetTextColor(StoppedTextColor);
                    Preference.m_label.color = StoppedTextColor;
                }
            }
        }

        private sealed class TimetablePage
        {
            internal TimetableRowDraft[] Rows;
            internal int Selected = -1;
            private readonly ServicePeriod[][] originals;
            private readonly int groupIndex;

            internal TimetablePage(ServicePeriod[][] week, int groupIndex)
            {
                this.groupIndex = groupIndex;
                ServicePeriod[] representative = DayPeriods(week, GroupDays[groupIndex]);
                int size = representative.Length;
                var days = new ServicePeriod[Calendar.DaysPerWeek][];
                for (int day = 0; day < days.Length; day++)
                {
                    if (DayGroups[day] != groupIndex) continue;
                    days[day] = week != null && day < week.Length && week[day] != null ? week[day] : representative;
                    size = Math.Max(size, days[day].Length);
                }
                if (size > Calendar.MaxPeriods) throw new ArgumentException("时段数量无效。");
                Rows = new TimetableRowDraft[size];
                originals = new ServicePeriod[Calendar.MaxPeriods][];
                for (int i = 0; i < Rows.Length; i++)
                {
                    var originalDays = new ServicePeriod[Calendar.DaysPerWeek];
                    ServicePeriod range = PeriodAt(representative, i);
                    for (int day = 0; day < days.Length; day++)
                    {
                        originalDays[day] = PeriodAt(days[day], i);
                        if (range == null) range = originalDays[day];
                    }
                    var row = new TimetableRowDraft(PeriodAt(representative, i), range);
                    foreach (ServicePeriod period in originalDays) row.CheckGroupedPreference(period);
                    originals[i] = originalDays;
                    Rows[i] = row;
                }
            }

            private TimetablePage(int groupIndex, int size)
            {
                this.groupIndex = groupIndex;
                Rows = new TimetableRowDraft[size];
                originals = new ServicePeriod[Calendar.MaxPeriods][];
            }

            internal TimetablePage Shifted(int step)
            {
                var shifted = new TimetablePage(groupIndex, Rows.Length);
                shifted.Selected = Selected;
                for (int row = 0; row < Rows.Length; row++)
                {
                    ServicePeriod[] days = ReadRow(row);
                    for (int day = 0; day < days.Length; day++)
                        if (days[day] != null) days[day] = ShiftPeriod(days[day], step);
                    shifted.StoreRow(row, days);
                    // Keep the typed headway even on a temporarily stopped row.
                    shifted.Rows[row].KeepInterval(Rows[row].Interval);
                }
                return shifted;
            }

            private static long MovedTime(long ticks, int step)
            {
                long moved = ticks + step * Calendar.TicksPerMinute;
                if (moved < 0 || moved > Calendar.TicksPerDay + 6 * TimeSpan.TicksPerHour)
                    throw new ArgumentException(TimetableText.Local("整体调时不能早于当日 00:00 或晚于次日 06:00。",
                        "Keep all times between 00:00 and 06:00 the following day."));
                return moved;
            }

            private static LegacyDeparture[] ShiftDepartures(LegacyDeparture[] source, int step,
                ref int first, ref int end)
            {
                if (source == null) return null;
                var rows = new LegacyDeparture[source.Length];
                for (int i = 0; i < rows.Length; i++)
                {
                    LegacyDeparture row = source[i];
                    long time = MovedTime(row.Ticks, step);
                    rows[i] = new LegacyDeparture(time, row.PreferSize, row.TrainConfiguration, row.LegacyTableIndex);
                    int minute = (int)(time / Calendar.TicksPerMinute % Calendar.MinutesPerDay);
                    first = Math.Min(first, minute);
                    end = Math.Max(end, minute + 1);
                }
                return rows;
            }

            private static ServicePeriod ShiftPeriod(ServicePeriod period, int step)
            {
                // The leading 00:00 closure in a default day is a boundary,
                // not a departure. Move its end along with the first service.
                bool midnightOff = period.StartTicks == 0 && period.IntervalMinutes == 0;
                if (period.ImportedRows != null)
                {
                    // Native buckets use whole minutes on the wall clock, but
                    // their precise departures and headway anchors own day offsets.
                    int first = midnightOff ? 0 : Math.Max(0, period.StartMinute + step);
                    int end = Math.Min(Calendar.MinutesPerDay, period.EndMinute + step);
                    var rows = ShiftDepartures(period.ImportedRows, step, ref first, ref end);
                    var source = ShiftDepartures(period.HeadwaySourceRows, step, ref first, ref end);
                    first = Math.Min(first, Calendar.MinutesPerDay - 1);
                    ServicePeriod shifted = ServicePeriod.Imported(first, Math.Max(end, first + 1), period.IntervalMinutes, rows);
                    if (rows.Length == 0) shifted = shifted.WithVehiclePreference(period.PreferSize, period.TrainConfiguration);
                    return source == null ? shifted : shifted.WithHeadwaySource(source);
                }
                long start = midnightOff ? 0 : MovedTime(period.StartTicks, step);
                long finish = midnightOff && period.EndTicks == 0 ? 0 : MovedTime(period.EndTicks, step);
                if (finish - start > Calendar.TicksPerDay)
                    throw new ArgumentException(TimetableText.Local("每个时段最长 24 小时。", "Each period can last at most 24 hours."));
                if (period.VehiclePattern != null)
                    return ServicePeriod.WithVehiclePattern(start, finish, period.IntervalMinutes, period.PreferSize,
                        period.TrainConfiguration, period.VehiclePattern);
                return ServicePeriod.Exact(start, finish, period.IntervalMinutes, period.PreferSize, period.TrainConfiguration);
            }

            internal void Edit(int action)
            {
                int index = Selected;
                if (action == 0 && (index >= 0 || Rows.Length == 0) && Rows.Length < Calendar.MaxPeriods)
                {
                    ServicePeriod[] previous = index < 0 ? null : ReadRow(index);
                    ServicePeriod fallback = previous == null ? null : Representative(previous);
                    var inserted = new ServicePeriod[Calendar.DaysPerWeek];
                    for (int day = 0; day < inserted.Length; day++)
                    {
                        if (DayGroups[day] != groupIndex) continue;
                        ServicePeriod anchor = previous == null ? null : previous[day] ?? fallback;
                        long tick = anchor == null ? 360 * Calendar.TicksPerMinute : anchor.EndTicks;
                        inserted[day] = ServicePeriod.Exact(tick, tick, 0, 0, 0);
                    }
                    Array.Resize(ref Rows, Rows.Length + 1);
                    Array.Copy(Rows, index + 1, Rows, index + 2, Rows.Length - index - 2);
                    Array.Copy(originals, index + 1, originals, index + 2, Rows.Length - index - 2);
                    Selected = index + 1;
                    StoreRow(Selected, inserted);
                    return;
                }
                if (index < 0) return;
                if (action == 1)
                {
                    Remove(0);
                    return;
                }
                if (action != 2 && action != 3) return;
                int other = index + (action == 2 ? -1 : 1);
                if (other < 0 || other >= Rows.Length) return;
                ServicePeriod[] moved = ReadRow(index);
                ServicePeriod[] before = other == 0 ? ReadRow(0) : ReadRow(other - 1 == index ? other : other - 1);
                ServicePeriod[] after = other == Rows.Length - 1 ? ReadRow(Rows.Length - 1) :
                    ReadRow(other + 1 == index ? other : other + 1);
                for (int day = 0; day < moved.Length; day++)
                {
                    if (moved[day] == null) continue;
                    ServicePeriod previous = before[day] ?? Representative(before);
                    ServicePeriod next = after[day] ?? Representative(after);
                    long start = other == 0 ? previous.StartTicks : previous.EndTicks;
                    long end = other == Rows.Length - 1 ? next.EndTicks : next.StartTicks;
                    if (other == 0) end = start;
                    if (other == Rows.Length - 1) start = end;
                    moved[day] = Retime(moved[day], start, end);
                }
                Rows[index] = Rows[other];
                originals[index] = originals[other];
                StoreRow(other, moved);
                Selected = other;
            }

            internal void Remove(int fill)
            {
                int index = Selected;
                if (index < 0 || index >= Rows.Length) return;
                if (fill != 0)
                {
                    int step = fill == 1 ? -1 : 1;
                    int boundary = index + step;
                    if (!CanFill(index, step)) return;
                    ServicePeriod[] deleted = ReadRow(index);
                    ServicePeriod[] neighbour = ReadRow(boundary);
                    var replacements = new ServicePeriod[Calendar.DaysPerWeek];
                    for (int day = 0; day < deleted.Length; day++)
                    {
                        if (deleted[day] == null) continue;
                        ServicePeriod period = neighbour[day];
                        if (period != null && period.IntervalMinutes != 0 &&
                            (fill == 1 ? period.EndTicks >= deleted[day].StartTicks : period.StartTicks <= deleted[day].EndTicks))
                        {
                            neighbour[day] = fill == 1
                                ? Retime(period, period.StartTicks, Math.Max(period.EndTicks, deleted[day].EndTicks))
                                : Retime(period, Math.Min(period.StartTicks, deleted[day].StartTicks), period.EndTicks);
                            continue;
                        }
                        // An intervening gap or closure remains in effect. Only
                        // the deleted span inherits the nearest operating policy.
                        for (int row = boundary; row >= 0 && row < Rows.Length; row += step)
                        {
                            period = Rows[row].Read(originals[row][day]);
                            if (period == null || period.IntervalMinutes == 0) continue;
                            if (deleted[day].StartTicks < deleted[day].EndTicks)
                                replacements[day] = Retime(period, deleted[day].StartTicks, deleted[day].EndTicks);
                            break;
                        }
                    }
                    StoreRow(boundary, neighbour);
                    if (Representative(replacements) != null) { StoreRow(index, replacements); return; }
                }
                int tail = Rows.Length - index - 1;
                Array.Copy(Rows, index + 1, Rows, index, tail);
                Array.Copy(originals, index + 1, originals, index, tail);
                Array.Resize(ref Rows, Rows.Length - 1);
                originals[Rows.Length] = null;
                Selected = Math.Min(index, Rows.Length - 1);
            }

            internal bool CanFill(int index, int step)
            {
                for (int row = index + step; row >= 0 && row < Rows.Length; row += step)
                    if (!Rows[row].Stopped) return true;
                return false;
            }

            internal int ConnectBoundary(int index, int field, string previousText)
            {
                bool start = field == TimetableValue.Start;
                int neighbourIndex = index + (start ? -1 : 1);
                if (neighbourIndex < 0 || neighbourIndex >= Rows.Length) return -1;
                TimetableRowDraft row = Rows[index];
                string currentText = start ? row.Start : row.End;
                ServicePeriod[] before;
                if (start) row.Start = previousText;
                else row.End = previousText;
                try { before = ReadRow(index); }
                finally
                {
                    if (start) row.Start = currentText;
                    else row.End = currentText;
                }
                ServicePeriod[] adjusted = ReadRow(index);
                ServicePeriod[] neighbour = ReadRow(neighbourIndex);
                bool linked = false;
                for (int day = 0; day < adjusted.Length; day++)
                {
                    if (before[day] == null || adjusted[day] == null || neighbour[day] == null) continue;
                    ServicePeriod period = neighbour[day];
                    if (start ? period.EndTicks != before[day].StartTicks
                        : period.StartTicks != before[day].EndTicks) continue;
                    neighbour[day] = start
                        ? Retime(period, period.StartTicks, adjusted[day].StartTicks)
                        : Retime(period, adjusted[day].EndTicks, period.EndTicks);
                    linked = true;
                }
                if (!linked) return -1;
                StoreRow(neighbourIndex, neighbour);
                return neighbourIndex;
            }

            private static ServicePeriod Retime(ServicePeriod period, long start, long end)
            {
                if (end < start || end - start > Calendar.TicksPerDay ||
                    end > Calendar.TicksPerDay + 6 * TimeSpan.TicksPerHour)
                    throw new ArgumentException("接续后的时段时间无效，请检查相邻时段。");
                if (period.StartTicks == start && period.EndTicks == end) return period;
                return ServicePeriod.Exact(start, end, period.IntervalMinutes, period.PreferSize, period.TrainConfiguration);
            }

            private ServicePeriod[] ReadRow(int index)
            {
                var values = new ServicePeriod[Calendar.DaysPerWeek];
                for (int day = 0; day < values.Length; day++)
                    if (DayGroups[day] == groupIndex) values[day] = Rows[index].Read(originals[index][day]);
                return values;
            }

            private ServicePeriod Representative(ServicePeriod[] values)
            {
                return values[GroupDays[groupIndex]] ?? Array.Find(values, delegate(ServicePeriod period) { return period != null; });
            }

            private void StoreRow(int index, ServicePeriod[] values)
            {
                ServicePeriod range = Representative(values);
                if (range == null) return;
                var row = new TimetableRowDraft(values[GroupDays[groupIndex]], range);
                foreach (ServicePeriod period in values) row.CheckGroupedPreference(period);
                originals[index] = values;
                Rows[index] = row;
            }

            private static ServicePeriod PeriodAt(ServicePeriod[] periods, int index)
            {
                return periods != null && index < periods.Length ? periods[index] : null;
            }

            internal DaySchedule Read(Direction direction, int operatingDay)
            {
                var periods = new List<ServicePeriod>();
                for (int i = 0; i < Rows.Length; i++)
                {
                    try
                    {
                        ServicePeriod period = Rows[i].Read(originals[i][operatingDay]);
                        if (period != null) periods.Add(period);
                    }
                    catch (ArgumentException error)
                    {
                        throw new ArgumentException(String.Format("{0} {1}第 {2} 段：{3}", DayNames[operatingDay],
                            direction == Direction.Down ? TimetableText.Local("下行", "Outbound") : TimetableText.Local("上行", "Inbound"), i + 1, error.Message));
                    }
                }
                return new DaySchedule(direction, operatingDay, periods);
            }
        }

        private sealed class TimetableRowDraft
        {
            private readonly ServicePeriod defaultRange;
            private readonly string initialStart;
            private readonly string initialEnd;
            private string initialInterval;
            private readonly bool initialStopped;
            private bool vehicleChanged;
            internal string Start;
            internal string End;
            internal string Interval;
            internal bool Stopped;
            internal int PreferSize { get; private set; }
            internal uint TrainConfiguration { get; private set; }

            internal TimetableRowDraft(ServicePeriod original, ServicePeriod fallback)
            {
                defaultRange = fallback;
                ServicePeriod range = (original ?? fallback).WithLargestVehiclePreference();
                Start = initialStart = TimetableValue.Format(TimetableValue.Start, range.StartMinute);
                End = initialEnd = TimetableValue.Format(TimetableValue.End, range.EndMinute);
                Interval = initialInterval = range.IsSingle ? TimetableValue.Format(TimetableValue.Interval, ServicePeriod.FirstOnly) : TimetableValue.Format(TimetableValue.Interval,
                    range.IntervalMinutes == 0 ? 10 : range.IntervalMinutes);
                Stopped = initialStopped = range.IntervalMinutes == 0 && !range.IsSingle;
                PreferSize = range.PreferSize;
                TrainConfiguration = range.TrainConfiguration;
                vehicleChanged = original != null && (original.HasMixedVehiclePreferences
                    || original.PreferSize != range.PreferSize || original.TrainConfiguration != range.TrainConfiguration);
            }

            internal void KeepInterval(string text)
            {
                Interval = initialInterval = text;
            }

            internal void CheckGroupedPreference(ServicePeriod period)
            {
                if (period == null || period.IntervalMinutes == 0) return;
                ServicePeriod largest = period.WithLargestVehiclePreference();
                if (largest.PreferSize > PreferSize)
                {
                    PreferSize = largest.PreferSize;
                    TrainConfiguration = largest.TrainConfiguration;
                    vehicleChanged = true;
                }
                if (period.HasMixedVehiclePreferences || period.PreferSize != PreferSize
                    || period.TrainConfiguration != TrainConfiguration) vehicleChanged = true;
            }

            internal void SetVehiclePreference(int size, uint configuration)
            {
                PreferSize = size;
                TrainConfiguration = configuration;
                vehicleChanged = true;
            }

            private bool SameTime
            {
                get { return Start == initialStart && End == initialEnd && Interval == initialInterval && Stopped == initialStopped; }
            }

            internal ServicePeriod Read(ServicePeriod original)
            {
                if (SameTime)
                    return vehicleChanged && original != null ? original.WithVehiclePreference(PreferSize, TrainConfiguration) : original;

                ServicePeriod basePeriod = original ?? defaultRange;
                int start = basePeriod.StartMinute;
                int end = basePeriod.EndMinute;
                int interval = basePeriod.IntervalMinutes;
                bool changeStart = Start != initialStart;
                bool changeEnd = End != initialEnd;
                if (changeStart && !TimetableValue.TryRead(Start, TimetableValue.Start, out start))
                    throw new ArgumentException("开始时间应为 00:00 至 23:59。");
                if (changeStart && basePeriod.StartMinute >= Calendar.MinutesPerDay) start += Calendar.MinutesPerDay;
                if (changeEnd && !TimetableValue.TryRead(End, TimetableValue.End, out end))
                    throw new ArgumentException("请输入有效的结束时间，例如 08:30 或 00:20。");
                bool active = Stopped == initialStopped ? basePeriod.IntervalMinutes != 0 : !Stopped;
                if (!active) interval = 0;
                else if (Interval != initialInterval || interval == 0)
                {
                    if (!TimetableValue.TryRead(Interval, TimetableValue.Interval, out interval))
                        throw new ArgumentException("班距应为大于零的整数分钟、首尾或单班。");
                }
                if (end < start) end += Calendar.MinutesPerDay;
                if (end - start > Calendar.MinutesPerDay)
                    throw new ArgumentException("每个时段最长 24 小时。");
                if (active && interval < ServicePeriod.FirstAndLast && (Interval != initialInterval || basePeriod.IntervalMinutes == 0))
                    interval = end == start ? ServicePeriod.FirstOnly : interval >= end - start ? ServicePeriod.FirstAndLast : interval;
                var edited = interval >= ServicePeriod.FirstAndLast
                    ? ServicePeriod.Exact(changeStart ? start * Calendar.TicksPerMinute : basePeriod.StartTicks,
                        changeEnd ? end * Calendar.TicksPerMinute : basePeriod.EndTicks,
                        interval, basePeriod.PreferSize, basePeriod.TrainConfiguration)
                    : basePeriod.WithTiming(start, end, interval, changeStart, changeEnd);
                return vehicleChanged ? edited.WithVehiclePreference(PreferSize, TrainConfiguration) : edited;
            }
        }
    }

    public sealed class BusTimetablePeriodInput : MonoBehaviour
    {
        internal BusTimetableWindow Owner;
        internal int Direction;
        internal int Index;
        internal bool Selected;

        internal void Select() { Owner.SelectPeriod(Direction, Index); }
        private void OnPress(bool pressed) { if (pressed) Select(); }
        private void OnBusRow(bool stopped) { Select(); Owner.OnBusRow(stopped); }
    }

    public sealed class BusTimetableDropdownPress : MonoBehaviour
    {
        internal Button Arrow;
        internal DropdownBox Dropdown;
        private DialogWindow layered;

        private void OnPress(bool pressed)
        {
            if (pressed && Arrow != null && Arrow.Enabled)
                Arrow.gameObject.SendMessage("OnPress", true, SendMessageOptions.DontRequireReceiver);
        }

        private void LateUpdate()
        {
            DialogWindow list = Dropdown.m_listObject;
            if (list != null && list != layered) NativeTimetableControls.PrioritizeDialogHits(list.transform);
            layered = list;
        }
    }

    public sealed class BusTimetableFleetInput : MonoBehaviour
    {
        internal BusTimetableWindow Owner;
        internal int DirectionIndex;
        internal int PeriodIndex;

        private void OnBusFleet(int index) { Owner.SelectFleet(DirectionIndex, PeriodIndex, index); }
    }

    internal static class TimetableValue
    {
        internal const int Start = 0;
        internal const int End = 1;
        internal const int Interval = 2;

        internal static string Format(int field, int value)
        {
            if (field == Interval) return value == ServicePeriod.FirstOnly ? TimetableText.Local("单班", "Single") : value == ServicePeriod.FirstAndLast
                ? TimetableText.Local("首尾", "First/last") : value.ToString(CultureInfo.InvariantCulture);
            value %= Calendar.MinutesPerDay;
            return String.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", value / 60, value % 60);
        }

        internal static bool TryRead(string text, int field, out int value)
        {
            value = 0;
            if (String.IsNullOrEmpty(text)) return false;
            if (field == Interval)
            {
                if (text == "单班" || String.Equals(text, "Single", StringComparison.OrdinalIgnoreCase)) { value = ServicePeriod.FirstOnly; return true; }
                if (text == "首尾" || String.Equals(text, "First/last", StringComparison.OrdinalIgnoreCase)) { value = ServicePeriod.FirstAndLast; return true; }
                return Int32.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value)
                    && value > 0;
            }

            int colon = text.IndexOf(':');
            int hours;
            int minutes;
            if (colon < 1 || colon > 2 || text.Length != colon + 3
                || !Int32.TryParse(text.Substring(0, colon), NumberStyles.None, CultureInfo.InvariantCulture, out hours)
                || !Int32.TryParse(text.Substring(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture, out minutes)
                || minutes > 59 || hours >= (field == Start ? 24 : 48)) return false;

            value = hours * 60 + minutes;
            return true;
        }

        internal static int Step(int field, int value, int step)
        {
            if (field == Start || field == End)
                return (value + step + Calendar.MinutesPerDay) % Calendar.MinutesPerDay;
            if (step > 0 && value == Int32.MaxValue) return value;
            return Math.Max(1, value + step);
        }

        internal static int StepInterval(int value, int step, int duration)
        {
            int maximum = Math.Max(2, duration);
            int item = value == ServicePeriod.FirstOnly ? maximum + 1 : value >= maximum ? maximum : Math.Max(1, value);
            item = (item + step + maximum) % (maximum + 1) + 1;
            return item == maximum + 1 ? ServicePeriod.FirstOnly : item == maximum ? ServicePeriod.FirstAndLast : item;
        }
    }

    public sealed class TimetableValueInput : MonoBehaviour
    {
        // The classic runtime importer supports integer constants in the field table.
        internal const int ArrowPercent = 65;
        internal const int ArrowSpacing = 9;
        internal BusTimetablePeriodInput Selection;
        private UIInput input;
        private TimeEdit edit;
        private int field;
        private BusTimetableWindow owner;
        private RepeatingButton up;
        private RepeatingButton down;
        private string connectedText;

        internal static TimetableValueInput Create(TimeEdit source, Transform parent, float x, int field, BusTimetableWindow owner, float y, int width)
        {
            GameObject clone = NativeTimetableControls.Clone(source.transform, parent, x, y);
            var control = (TimetableValueInput)clone.AddComponent(typeof(TimetableValueInput));
            control.owner = owner;
            control.field = field;
            control.edit = (TimeEdit)clone.GetComponent(typeof(TimeEdit));
            control.edit.m_interval = 60;
            control.edit.m_receiver = null;
            control.edit.m_label.text = String.Empty;
            control.up = control.BindArrow("Up Button", 1);
            control.down = control.BindArrow("Down Button", -1);
            NativeTimetableControls.CompactTimeEdit(control.edit, width);
            control.input = (UIInput)clone.AddComponent(typeof(UIInput));
            control.input.label = control.edit.m_label;
            control.input.activeColor = Color.white;
            control.input.maxChars = field == TimetableValue.Interval ? 10 : 5;
            control.input.receiver = clone;
            control.input.changeAction = "OnBusText";
            return control;
        }

        private RepeatingButton BindArrow(string name, int step)
        {
            var button = (RepeatingButton)transform.Find(name).GetComponent(typeof(RepeatingButton));
            // Resize the native complete button, retaining icon/sprite depth and proportions.
            const float scale = ArrowPercent / 100f, offset = ArrowSpacing / 2f;
            button.transform.localScale = new Vector3(scale, scale, 1);
            Vector3 position = button.transform.localPosition;
            button.transform.localPosition = new Vector3(position.x, step > 0 ? offset : -offset, position.z);
            button.m_target = gameObject;
            button.m_event = "OnBusStep";
            button.m_object = step;
            return button;
        }

        internal string Text
        {
            get { return input.text; }
            set
            {
                input.text = value;
                connectedText = value;
                int minutes;
                if (TimetableValue.TryRead(value, field, out minutes) && minutes < ServicePeriod.FirstAndLast)
                    edit.m_time = new DateTime((minutes % Calendar.MinutesPerDay) * Calendar.TicksPerMinute);
            }
        }

        internal void Deselect() { if (input.selected) input.selected = false; }

        internal void Enable(bool enabled)
        {
            if (!enabled) Deselect();
            input.enabled = enabled;
            collider.enabled = enabled;
            up.Enabled = enabled;
            up.collider.enabled = enabled;
            down.Enabled = enabled;
            down.collider.enabled = enabled;
            SetTextColor(enabled ? Color.white : new Color(0.7f, 0.75f, 0.82f, 0.5f));
        }

        internal void SetTextColor(Color color)
        {
            input.activeColor = color;
            edit.m_label.color = color;
        }

        private void OnBusStep(object value)
        {
            Selection.Select();
            Deselect();
            string previousText = connectedText;
            int minutes;
            if (!TimetableValue.TryRead(Text, field, out minutes)) minutes = edit.m_time.Hour * 60 + edit.m_time.Minute;
            int next = field == TimetableValue.Interval
                ? TimetableValue.StepInterval(minutes, (int)value, owner.IntervalDuration(Selection))
                : TimetableValue.Step(field, minutes, (int)value);
            Text = TimetableValue.Format(field, next);
            if (field == TimetableValue.Interval) owner.DraftChanged();
            else if (Text != previousText) owner.BoundaryChanged(Selection, field, previousText);
        }

        private void OnSelect(bool selected)
        {
            if (Selection == null) return;
            if (selected) { Selection.Select(); return; }
            int interval;
            if (field == TimetableValue.Interval && Text != connectedText &&
                TimetableValue.TryRead(Text, field, out interval) && interval < ServicePeriod.FirstAndLast &&
                interval >= owner.IntervalDuration(Selection))
            {
                Text = TimetableValue.Format(field, owner.IntervalDuration(Selection) == 0 ?
                    ServicePeriod.FirstOnly : ServicePeriod.FirstAndLast);
            }
        }
        private void OnBusText()
        {
            int minutes;
            if (field != TimetableValue.Interval && Text != connectedText && Text.Length == 5 &&
                TimetableValue.TryRead(Text, field, out minutes))
            {
                string previousText = connectedText;
                connectedText = Text;
                owner.BoundaryChanged(Selection, field, previousText);
            }
            else owner.DraftChanged();
        }
        private void OnSubmit() { Deselect(); }
    }

    public sealed class BusTimetableSearchField : MonoBehaviour
    {
        private BusTimetableWindow owner;
        private DropdownBox dropdown;
        private UIInput input;
        private bool defaults;
        private bool waitingForPointerRelease;

        internal static BusTimetableSearchField Attach(DropdownBox dropdown, BusTimetableWindow owner, bool defaults)
        {
            var relay = (BusTimetableDropdownPress)dropdown.GetComponent(typeof(BusTimetableDropdownPress));
            if (relay != null) Object.Destroy(relay);
            var field = (BusTimetableSearchField)dropdown.gameObject.AddComponent(typeof(BusTimetableSearchField));
            field.owner = owner;
            field.dropdown = dropdown;
            field.defaults = defaults;
            field.input = (UIInput)dropdown.gameObject.AddComponent(typeof(UIInput));
            field.input.label = NativeTimetableControls.Label(dropdown.m_label, dropdown.transform,
                -BusTimetableWindow.FooterDropdownWidth / 2f + 8, dropdown.m_label.transform.localPosition.y, String.Empty);
            field.input.label.lineWidth = BusTimetableWindow.FooterDropdownWidth - 30;
            field.input.label.multiLine = false;
            field.input.label.gameObject.SetActive(false);
            field.input.activeColor = Color.white;
            field.input.maxChars = 48;
            field.input.receiver = dropdown.gameObject;
            field.input.changeAction = "OnBusSearch";
            field.input.enabled = false;
            return field;
        }

        internal void FocusSearch()
        {
            dropdown.m_label.gameObject.SetActive(false);
            input.label.gameObject.SetActive(true);
            input.enabled = true;
            input.text = String.Empty;
            QueueFocus();
        }

        internal void QueueFocus()
        {
            waitingForPointerRelease = true;
        }

        private void LateUpdate()
        {
            // NGUI assigns focus to the object that received the mouse-up.
            // Opening from the arrow must focus the text only after that click.
            if (!waitingForPointerRelease || Input.GetMouseButton(0)) return;
            waitingForPointerRelease = false;
            input.selected = false;
            input.selected = true;
        }

        internal void FinishSearch()
        {
            waitingForPointerRelease = false;
            if (input.selected) input.selected = false;
            input.enabled = false;
            input.label.gameObject.SetActive(false);
            dropdown.m_label.gameObject.SetActive(true);
        }

        private void OnPress(bool pressed)
        {
            if (pressed) owner.PressSearchField(defaults);
        }

        private void OnBusSearch()
        {
            if (input.enabled) owner.UpdateSearchField(this, input.text);
        }
    }

    public sealed class BusTimetableSearchMenu : MonoBehaviour
    {
        private const int MaxVisibleRows = 16;
        private const int RowHeight = 24;
        private BusTimetableWindow owner;
        private BusTimetableBinding binding;
        private string[] labels;
        private int[] matches;
        private Button[] rows;
        private CreateRowStyle[] styles;
        private UILabel empty;
        private BusTimetableSearchField field;
        private ScrollBar scroll;
        private Transform extent;
        private int openedFrame;
        private int first = -1;
        internal bool Defaults;

        internal static BusTimetableSearchMenu Open(TimetableDialog prefab, Transform editor, BusTimetableSearchField field,
            BusTimetableBinding binding, string[] options, BusTimetableWindow owner, bool defaults)
        {
            var panel = (TimetableDialog)((FloatingWindow)prefab).CreateInstance(editor.parent, editor.localPosition, false);
            var menu = (BusTimetableSearchMenu)panel.gameObject.AddComponent(typeof(BusTimetableSearchMenu));
            menu.owner = owner;
            menu.binding = binding;
            menu.labels = options;
            menu.field = field;
            menu.Defaults = defaults;
            menu.openedFrame = Time.frameCount;
            var viewport = NativeTimetableControls.LogicalViewport(editor);
            Vector3 origin = editor.parent.InverseTransformPoint(field.transform.position);
            int width = BusTimetableWindow.FooterDropdownWidth;
            int count = VisibleDropdownRows(options.Length, origin.y, viewport.y);
            int height = 4 + count * RowHeight;
            NativeTimetableControls.Frame(panel, width, height, String.Empty, "OnBusCloseSearch", false);
            panel.m_titleLabel.gameObject.SetActive(false);
            panel.transform.Find("Close Button").gameObject.SetActive(false);
            Transform cover = panel.transform.Find("Cover");
            if (cover != null) cover.gameObject.SetActive(false);
            NativeTimetableControls.Move(panel.transform, origin.x, origin.y - 13 - height / 2f);

            menu.empty = NativeTimetableControls.Label(prefab.m_titleLabel, menu.transform,
                -width / 2 + 8, height / 2 - 13, TimetableText.Local("没有匹配的时刻表", "No matching timetables"));
            menu.rows = new Button[count];
            menu.styles = new CreateRowStyle[count];
            menu.scroll = NativeTimetableControls.PreviewScroll(prefab, panel, 0, 0,
                width - 4, count * RowHeight, count * RowHeight);
            menu.extent = menu.scroll.m_scrollArea.transform.Find("Timetable Content Extent");
            var hit = (BoxCollider)menu.scroll.m_scrollArea.collider;
            hit.size = new Vector3(12, hit.size.y, hit.size.z);
            hit.center = new Vector3((width - 16) / 2f, 0, hit.center.z);
            for (int i = 0; i < count; i++)
            {
                Button row = NativeTimetableControls.Push(prefab, menu.transform, -6,
                    height / 2f - 2 - RowHeight / 2f - i * RowHeight,
                    width - 16, String.Empty, menu.gameObject, "OnBusChoose", i);
                menu.rows[i] = row;
                var wheel = (BusTimetablePreviewScroll)row.gameObject.AddComponent(typeof(BusTimetablePreviewScroll));
                wheel.Scroll = menu.scroll;
            }
            panel.BringToFront(false);
            NativeTimetableControls.PrioritizeDialogHits(panel.transform);
            menu.SetFilter(String.Empty);
            return menu;
        }

        internal static int VisibleDropdownRows(int options, float fieldY, float viewHeight)
        {
            int availableRows = (int)((fieldY + viewHeight / 2 - 22) / RowHeight);
            return Math.Max(1, Math.Min(MaxVisibleRows, Math.Min(options, availableRows)));
        }

        internal bool Owns(BusTimetableSearchField source) { return source == field; }

        internal static int[] Filter(string query, bool defaults, string[] labels, BusTimetableBinding binding)
        {
            string[] words = (query ?? String.Empty).Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            var matches = new List<int>();
            bool own = !defaults && IsExactLine(query, binding.LineName, binding.LineNumber);
            int ownCount = defaults ? 0 : Math.Min(BusTimetableWindow.OwnCopyCount(binding), labels.Length);
            for (int i = 0; i < labels.Length; i++)
            {
                if (own && i < ownCount)
                {
                    matches.Add(i);
                    continue;
                }
                string name = labels[i], number = null;
                if (!defaults && i < ownCount)
                {
                    number = binding.LineNumber;
                    name += " " + binding.LineName;
                }
                else if (!defaults && binding.CopySourceNumbers != null && i - ownCount < binding.CopySourceNumbers.Length)
                    number = binding.CopySourceNumbers[i - ownCount];
                // Different modes number their lines independently. An exact
                // match on our own number must not mask another line with it.
                if (own && !IsExactLine(query, name, number)) continue;
                string key = SearchKey(name) + " " + SearchKey(number);
                bool matched = true;
                foreach (string word in words)
                    if (!key.Contains(SearchKey(word))) { matched = false; break; }
                if (matched) matches.Add(i);
            }
            return matches.ToArray();
        }

        private static bool IsExactLine(string word, string name, string number)
        {
            string key = SearchKey(word);
            if (key.Length == 0) return false;
            if (key == SearchKey(name)) return true;
            foreach (string alias in (number ?? String.Empty).Split(' '))
                if (key == SearchKey(alias)) return true;
            return false;
        }

        private static string SearchKey(string text)
        {
            var key = new StringBuilder();
            string value = (text ?? String.Empty).Normalize(NormalizationForm.FormKC).ToUpperInvariant()
                .Replace("无轨电车", "无轨").Replace("無軌電車", "无轨")
                .Replace("有轨电车", "有轨").Replace("有軌電車", "有轨")
                .Replace("线路", "").Replace("線路", "").Replace("路", "");
            foreach (char c in value)
                if (Char.IsLetterOrDigit(c)) key.Append(c);
            return key.ToString();
        }

        internal void SetFilter(string query)
        {
            matches = Filter(query, Defaults, labels, binding);
            int height = rows.Length * RowHeight;
            NativeTimetableControls.ResizeScrollContent(scroll, height, Math.Max(height, matches.Length * RowHeight), true);
            scroll.gameObject.SetActive(matches.Length > rows.Length);
            scroll.m_scrollArea.collider.enabled = matches.Length > rows.Length;
            first = -1;
            RefreshRows();
        }

        private void RefreshRows()
        {
            int extra = Math.Max(0, matches.Length - rows.Length);
            int start = Math.Max(0, Math.Min(extra, (int)(extent.localPosition.y / RowHeight + extra / 2f + 0.01f)));
            if (start == first) return;
            first = start;
            empty.gameObject.SetActive(matches.Length == 0);
            for (int rowIndex = 0; rowIndex < rows.Length; rowIndex++)
            {
                Button row = rows[rowIndex];
                bool visible = start + rowIndex < matches.Length;
                row.gameObject.SetActive(visible);
                if (!visible) continue;
                int index = matches[start + rowIndex];
                NativeTimetableControls.SetText((UILabel)row.GetComponentInChildren(typeof(UILabel)), labels[index]);
                CreateRowStyle create = styles[rowIndex];
                bool isCreate = Defaults && index == labels.Length - 1;
                if (isCreate && create == null)
                {
                    create = styles[rowIndex] = new CreateRowStyle(row);
                }
                if (create != null)
                {
                    create.Restore(row);
                    if (isCreate) StyleCreateRow(row.gameObject);
                }
                if (Defaults)
                {
                    var tooltip = (Tooltip)row.GetComponent(typeof(Tooltip));
                    if (tooltip == null) tooltip = (Tooltip)row.gameObject.AddComponent(typeof(Tooltip));
                    tooltip.m_tooltipText = isCreate ? TimetableText.Local("创建默认时刻表", "New Timetable Preset") :
                        TimetableText.Local("左键单击应用该默认时刻表\n右键单击编辑该默认时刻表", "Left-click to apply this preset\nRight-click to edit this preset");
                }
            }
        }

        private void Update()
        {
            RefreshRows();
            if (Time.frameCount <= openedFrame || !Input.GetMouseButtonDown(0) && !Input.GetMouseButtonDown(1)) return;
            GameObject hovered = UICamera.hoveredObject;
            if (hovered == null || hovered.transform != transform && !hovered.transform.IsChildOf(transform))
            {
                if (hovered != null && (hovered == field.gameObject || hovered.transform.IsChildOf(field.transform))) return;
                Close();
                return;
            }
            if (!Defaults || !Input.GetMouseButtonDown(1)) return;
            for (int i = 0; i < rows.Length && first + i < matches.Length; i++)
                if (hovered == rows[i].gameObject && matches[first + i] != labels.Length - 1)
                {
                    owner.ChooseSearchOption(matches[first + i], Defaults, true);
                    return;
                }
        }

        private void OnBusChoose(object row)
        {
            int index = first + (int)row;
            if (index < matches.Length) owner.ChooseSearchOption(matches[index], Defaults, false);
        }

        private void OnBusCloseSearch() { Close(); }

        internal void Close()
        {
            if (!gameObject.activeSelf) return;
            if (field != null) field.FinishSearch();
            if (owner != null) owner.SearchMenuClosed(this);
            gameObject.SetActive(false);
            Object.Destroy(gameObject);
        }

        private sealed class CreateRowStyle
        {
            private readonly UIFont font;
            private readonly Color color;
            private readonly UIAtlas atlas;
            private readonly string regular, hover, pressed;
            private readonly Vector3 scale, position;
            private readonly UIWidget.Pivot pivot;
            private readonly int width;

            internal CreateRowStyle(Button row)
            {
                var label = (UILabel)row.GetComponentInChildren(typeof(UILabel));
                font = label.font;
                color = label.color;
                scale = label.transform.localScale;
                position = label.transform.localPosition;
                pivot = label.pivot;
                width = label.lineWidth;
                atlas = row.spriteObject.atlas;
                regular = row.regularSprite;
                hover = row.hoverSprite;
                pressed = row.pressedSprite;
            }

            internal void Restore(Button row)
            {
                var label = (UILabel)row.GetComponentInChildren(typeof(UILabel));
                label.font = font;
                label.color = color;
                label.transform.localScale = scale;
                label.transform.localPosition = position;
                label.pivot = pivot;
                label.lineWidth = width;
                row.spriteObject.atlas = atlas;
                row.spriteObject.spriteName = regular;
                row.regularSprite = regular;
                row.hoverSprite = hover;
                row.pressedSprite = pressed;
            }
        }
        private static void StyleCreateRow(GameObject row)
        {
            var label = (UILabel)row.GetComponentInChildren(typeof(UILabel));
            var button = (Button)row.GetComponent(typeof(Button));
            if (label == null || button == null) return;
            foreach (LineArea area in Resources.FindObjectsOfTypeAll(typeof(LineArea)))
            {
                if (area.m_controlGrid == null || area.m_controlGrid.m_prefab == null) continue;
                var item = (LineItem)area.m_controlGrid.m_prefab.GetComponent(typeof(LineItem));
                if (item == null || item.m_titleLabel == null || item.m_colorEffect == null) continue;
                label.font = item.m_titleLabel.font;
                label.color = item.m_titleLabel.color;
                label.transform.localScale = item.m_titleLabel.transform.localScale;
                GameObject target = item.m_colorEffect.tweenTarget;
                var nativeSurface = target == null ? null : (UISprite)target.GetComponent(typeof(UISprite));
                if (nativeSurface != null && button.spriteObject != null)
                {
                    button.spriteObject.atlas = nativeSurface.atlas;
                    button.spriteObject.spriteName = nativeSurface.spriteName;
                    button.regularSprite = button.hoverSprite = button.pressedSprite = nativeSurface.spriteName;
                }
                break;
            }
            label.pivot = UIWidget.Pivot.Left;
            label.multiLine = false;
            var hit = (BoxCollider)row.collider;
            NativeTimetableControls.Move(label.transform, -hit.size.x / 2 + 12, label.transform.localPosition.y);
            label.lineWidth = (int)hit.size.x - 24;
        }
    }

    public sealed class BusTimetableConfirmation : MonoBehaviour
    {
        internal ConfirmDialog Dialog;
        internal bool ToNew;

        private float lastWidth;
        private UIFont lastFont;
        private bool titleSet;

        internal static string Message(bool toNew)
        {
            if (TimetableText.English)
                return toNew
                    ? "Switch to the new timetable?\nThe legacy timetable will be converted to service periods using average headways. Directional timetables will be enabled. Both directions will start with the same timetable.\nSelect “Legacy Timetable” to switch back."
                    : "Switch to the legacy timetable?\nThe new timetable will be converted using average headways by service period. Directional timetables will be disabled for this save.\nSelect “New Timetable” to switch back.";
            return toNew
                ? "确定使用新时刻表吗？\n将按原时刻表自动按平均间隔转换为新时刻表，并启用上下行功能，上下行线路将默认使用同一时刻表。\n可通过“使用原时刻表”按钮切换回原时刻表。"
                : "确定使用原时刻表吗？\n将打开原始时刻表编辑器，自动按运营时段平均间隔转换为原时刻表。新时刻表及上下行功能将在该存档被禁用，\n可通过“使用新时刻表”按钮切换回新时刻表。";
        }

        internal static string RemoveMessage()
        {
            if (TimetableText.English)
                return "Delete this service period? This cannot be undone.\nChoose how to fill the gap.\n“Leave Gap” removes this period.\n“Extend Previous” extends the previous service period.\n“Extend Next” extends the next service period.";
            return "确定删除本时段？删除后不可恢复。\n请选择由什么时段补足：\n"
                + "“不补足”表示该时段从时刻表中直接删除；\n"
                + "“前一时段”表示前一发班时段覆盖该时段；\n"
                + "“后一时段”表示后一发班时段覆盖该时段。";
        }

        internal static string WrapMessage(string message, float width, Converter<string, float> measure)
        {
            const string BreakAfter = "，。；！？、";
            const string KeepWithPrevious = "，。；！？、：”）";
            var lines = new List<string>();
            foreach (string paragraph in message.Split('\n'))
            {
                int start = 0;
                while (start < paragraph.Length)
                {
                    int lastFit = start;
                    int lastClause = start;
                    for (int end = start + 1; end <= paragraph.Length; end++)
                    {
                        if (measure(paragraph.Substring(start, end - start)) > width) break;
                        if (end < paragraph.Length && (KeepWithPrevious.IndexOf(paragraph[end]) >= 0
                            || "“（".IndexOf(paragraph[end - 1]) >= 0)) continue;
                        lastFit = end;
                        if (BreakAfter.IndexOf(paragraph[end - 1]) >= 0 || Char.IsWhiteSpace(paragraph[end - 1])
                            || (end < paragraph.Length && Char.IsWhiteSpace(paragraph[end]))) lastClause = end;
                    }
                    int wrappedAt = lastFit == paragraph.Length || lastClause == start
                        ? Math.Max(start + 1, lastFit) : lastClause;
                    lines.Add(paragraph.Substring(start, wrappedAt - start).TrimEnd());
                    start = wrappedAt;
                    while (start < paragraph.Length && Char.IsWhiteSpace(paragraph[start])) start++;
                }
            }
            return String.Join("\n", lines.ToArray());
        }

        private void LateUpdate()
        {
            if (!titleSet)
            {
                NativeTimetableControls.SetText(Dialog.m_titleLabel, TimetableText.Local("切换时刻表", "Switch Timetable"));
                titleSet = true;
            }

            UILabel label = Dialog.m_textLabel;
            UIFont font = label.font;
            if (font == null) return;
            float bodyWidth = label.lineWidth;
            if (bodyWidth <= 0) bodyWidth = Mathf.Abs(Dialog.m_background.transform.localScale.x) - 40f;
            float width = Mathf.Max(1f, bodyWidth - 3f) / Mathf.Max(1f, Mathf.Abs(label.transform.localScale.x));
            if (font == lastFont && Mathf.Approximately(width, lastWidth)) return;
            lastFont = font;
            lastWidth = width;
            string text = WrapMessage(Message(ToNew), width,
                delegate(string line) { return font.CalculatePrintedSize(line, false).x; });
            if (TimetableText.English)
            {
                Vector3 frame = Dialog.m_background.transform.localScale;
                Transform ok = Dialog.transform.Find("OK Button");
                Transform cancel = Dialog.transform.Find("Cancel Button");
                float scale = Mathf.Max(1f, Mathf.Abs(label.transform.localScale.y));
                float textBottom = label.transform.localPosition.y - font.CalculatePrintedSize(text, false).y * scale;
                float buttonTop = Mathf.Max(ok.localPosition.y + ((BoxCollider)ok.collider).size.y / 2f,
                    cancel.localPosition.y + ((BoxCollider)cancel.collider).size.y / 2f);
                int growth = Mathf.CeilToInt(Mathf.Max(0f, buttonTop + 8f - textBottom));
                if (growth > 0)
                {
                    NativeTimetableControls.ResizeDialog(Dialog, Dialog.m_titleLabel, (int)frame.x, (int)frame.y + growth);
                    NativeTimetableControls.Move(label.transform, label.transform.localPosition.x, label.transform.localPosition.y + growth / 2f);
                    NativeTimetableControls.Move(ok, ok.localPosition.x, ok.localPosition.y - growth / 2f);
                    NativeTimetableControls.Move(cancel, cancel.localPosition.x, cancel.localPosition.y - growth / 2f);
                }
            }
            NativeTimetableControls.SetText(label, text);
        }
    }
}
