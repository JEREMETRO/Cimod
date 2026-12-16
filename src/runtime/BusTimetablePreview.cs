using System;
using System.Globalization;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Object = UnityEngine.Object;

namespace CIM2.Bus
{
    public sealed class BusTimetablePreview : MonoBehaviour
    {
        private const int RowHeight = 22;
        private const int FrameHeight = 98;
        private const int CellWidth = 360;
        private const int MinuteOffset = 58;
        private const int WindowGap = 12;
        private readonly List<PreviewColumn> columns = new List<PreviewColumn>();
        private readonly List<GameObject> generated = new List<GameObject>();
        private TimetableDialog prefab, window;
        private UILabel errorLabel;
        private int visibleRows;
        private int windowHeight;
        private Transform editorAnchor;
        private int windowWidth, columnWidth;
        private int ownerWidth;
        private int tokenWidth;
        private Button directionButton;
        private bool showingUp;
        private string[][] compactDown, compactUp;
        private int downTrips, upTrips;
        private bool closing;
        internal BusTimetableWindow Editor;

        private sealed class PreviewColumn
        {
            internal string[][] Text;
            internal TimetableHour[] Cells;
            internal UILabel[][] Minutes;
            internal UILabel Count;
            internal string Caption;
            internal ScrollBar Scroll;
            internal Transform Content;
            internal int Overflow;
            internal int First = -1;
        }

        internal static BusTimetablePreview Open(TimetableDialog prefab, Transform owner, string caption,
            int editorWidth, int editorHeight, Departure[] down, Departure[] up)
        {
            TimetableDialog window = (TimetableDialog)((FloatingWindow)prefab).CreateInstance(owner.parent,
                owner.localPosition + new Vector3(36, -18, 0), false);
            try
            {
                var preview = (BusTimetablePreview)window.gameObject.AddComponent(typeof(BusTimetablePreview));
                preview.prefab = prefab;
                preview.window = window;
                window.gameObject.name = "Bus Timetable Preview";
                Transform cover = window.transform.Find("Cover");
                if (cover != null) cover.gameObject.SetActive(false);
                preview.editorAnchor = owner;
                preview.ownerWidth = editorWidth;
                preview.ShowSchedule(caption, down, up);
                preview.PlaceBesideEditor(editorWidth, editorHeight);
                return preview;
            }
            catch
            {
                window.gameObject.SetActive(false);
                Object.Destroy(window.gameObject);
                throw;
            }
        }

        internal void PlaceBesideEditor(int editorWidth, int editorHeight)
        {
            Vector3 owner = editorAnchor.localPosition;
            Vector2 screen = NativeTimetableControls.LogicalViewport(editorAnchor);
            Vector2 position = PreviewPosition(new Vector2(owner.x, owner.y),
                new Vector2(editorWidth, editorHeight), new Vector2(windowWidth, windowHeight), screen);
            NativeTimetableControls.Move(transform, position.x, position.y);
        }

        internal static Vector2 PreviewPosition(Vector2 owner, Vector2 editor, Vector2 preview, Vector2 viewport)
        {
            float x = owner.x + (editor.x + preview.x) / 2 + WindowGap;
            float left = owner.x - (editor.x + preview.x) / 2 - WindowGap;
            float horizontal = Math.Max(0, (viewport.x - preview.x) / 2 - WindowGap);
            if (x > horizontal && left >= -horizontal) x = left;
            float vertical = Math.Max(0, (viewport.y - preview.y) / 2 - WindowGap);
            float y = owner.y + (editor.y - preview.y) / 2;
            return new Vector2(Math.Max(-horizontal, Math.Min(horizontal, x)),
                Math.Max(-vertical, Math.Min(vertical, y)));
        }

        internal static int AvailablePreviewWidth(float screenWidth, float ownerX, int editorWidth, bool dual)
        {
            int beside = (int)(screenWidth / 2 + Math.Abs(ownerX) - editorWidth / 2f - 2 * WindowGap);
            if (beside >= (dual ? 330 : 210)) return beside;
            return Math.Min(Math.Max(300, (int)screenWidth - 2 * WindowGap), dual ? 490 : 350);
        }

        private static bool HourWouldWrap(Departure[] ordered, int slots)
        {
            // The display list is already sorted. Two entries one row apart
            // in the same hour prove overflow. Keep 00 and next-day 00 distinct.
            for (int i = slots; i < ordered.Length; ++i)
                if (ordered[i].Ticks / TimeSpan.TicksPerHour == ordered[i - slots].Ticks / TimeSpan.TicksPerHour)
                    return true;
            return false;
        }

        internal static bool PreviewLayout(int available, int token, Departure[] down, Departure[] up,
            out int width, out int capacity)
        {
            bool dual = up != null;
            int limit = dual ? 10 : 25;
            int sideWidth = (available - 30) / 2;
            int sideSlots = Math.Max(1, (sideWidth - 76) / token);
            bool compact = dual && sideSlots < 5 && (HourWouldWrap(down, sideSlots) || HourWouldWrap(up, sideSlots));
            int usable = dual && !compact ? sideWidth : available - 20;
            width = Math.Min(76 + limit * token, usable);
            capacity = Math.Max(1, Math.Min(limit, (width - 76) / token));
            return compact;
        }

        private static string DirectionCaption(bool up)
        {
            return up ? TimetableText.Local("上行　总班次", "Inbound") : TimetableText.Local("下行　总班次", "Outbound");
        }

        private string SwitchCaption()
        {
            return showingUp ? TimetableText.Local("切换下行", "Show Outbound")
                : TimetableText.Local("切换上行", "Show Inbound");
        }

        private void OnBusPreviewDirection()
        {
            if (closing || directionButton == null || !directionButton.gameObject.activeSelf || columns.Count != 1) return;
            showingUp = !showingUp;
            // Reuse the same native rows, scroll area and minute labels in both directions.
            ShowDirection(true);
            RefreshRows();
        }

        private void ShowDirection(bool reset)
        {
            PreviewColumn column = columns[0];
            column.Caption = DirectionCaption(showingUp);
            UpdateColumn(column, showingUp ? compactUp : compactDown, showingUp ? upTrips : downTrips, reset);
            directionButton.gameObject.SetActive(true);
            NativeTimetableControls.SetText((UILabel)directionButton.GetComponentInChildren(typeof(UILabel)), SwitchCaption());
        }

        internal void ShowSchedule(string caption, Departure[] down, Departure[] up)
        {
            bool dual = up != null;
            int token = HasSeconds(down) || (dual && HasSeconds(up)) ? 44 : 28;
            Vector2 viewport = NativeTimetableControls.LogicalViewport(editorAnchor);
            int available = AvailablePreviewWidth(viewport.x, editorAnchor.localPosition.x, ownerWidth, dual);
            int width, capacity;
            bool compact = PreviewLayout(available, token, down, up, out width, out capacity);
            int sides = dual && !compact ? 2 : 1;
            int frameMargin = sides == 2 ? 30 : 20;
            string[][] downRows = BuildPreviewHourRows(down, capacity);
            string[][] upRows = dual ? BuildPreviewHourRows(up, capacity) : null;
            int count = dual ? Math.Max(downRows.Length, upRows.Length) : downRows.Length;
            int rows = VisiblePreviewRows(count, (int)viewport.y);
            compactDown = compact ? downRows : null;
            compactUp = compact ? upRows : null;
            downTrips = down.Length;
            upTrips = dual ? up.Length : 0;
            if (!compact) showingUp = false;
            if (errorLabel != null) errorLabel.gameObject.SetActive(false);
            if (rows == visibleRows && width == columnWidth && token == tokenWidth && columns.Count == sides
                && compact == (directionButton != null))
            {
                NativeTimetableControls.SetText(window.m_titleLabel, caption);
                if (compact) ShowDirection(false);
                else UpdateColumn(columns[0], downRows, down.Length, false);
                if (sides == 2) UpdateColumn(columns[1], upRows, up.Length, false);
                RefreshRows();
                return;
            }
            foreach (GameObject control in generated)
            {
                control.SetActive(false);
                Object.Destroy(control);
            }
            generated.Clear();
            errorLabel = null;
            columns.Clear();
            visibleRows = rows;
            columnWidth = width;
            tokenWidth = token;
            windowHeight = visibleRows * RowHeight + FrameHeight;
            directionButton = null;
            windowWidth = sides * width + frameMargin;
            NativeTimetableControls.Frame(window, windowWidth, windowHeight, caption, "OnBusPreviewClose", false);
            var nativeChildren = new List<GameObject>();
            foreach (Transform child in transform) nativeChildren.Add(child.gameObject);
            if (compact)
            {
                BuildColumn(prefab, window, showingUp ? upRows : downRows, showingUp ? upTrips : downTrips,
                    0, width, capacity, DirectionCaption(showingUp));
                int buttonWidth = TimetableText.English ? 116 : 90;
                columns[0].Count.lineWidth = width - buttonWidth - 10;
                columns[0].Count.multiLine = false;
                directionButton = NativeTimetableControls.Push(prefab, transform, (width - buttonWidth) / 2f,
                    windowHeight / 2 - 36, buttonWidth, SwitchCaption(), gameObject, "OnBusPreviewDirection", null);
            }
            else if (!dual) BuildColumn(prefab, window, downRows, down.Length, 0, width, capacity, TimetableText.Local("总班次", "Total"));
            else
            {
                float center = (width + 10) / 2f;
                BuildColumn(prefab, window, downRows, down.Length, -center, width, capacity, DirectionCaption(false));
                BuildColumn(prefab, window, upRows, up.Length, center, width, capacity, DirectionCaption(true));
            }
            NativeTimetableControls.Push(prefab, transform, windowWidth / 2 - 80, -windowHeight / 2 + 23, 130, TimetableText.Local("关闭", "Close"), gameObject, "OnBusPreviewClose", null);
            foreach (Transform child in transform)
                if (!nativeChildren.Contains(child.gameObject)) generated.Add(child.gameObject);
            NativeTimetableControls.PrioritizeDialogHits(window.transform);
            RefreshRows();
        }

        internal void Focus() { window.BringToFront(false); }

        internal void ShowError(string message)
        {
            if (directionButton != null) directionButton.gameObject.SetActive(false);
            foreach (PreviewColumn column in columns)
            {
                column.Count.gameObject.SetActive(false);
                column.Scroll.gameObject.SetActive(false);
                column.Scroll.m_scrollArea.collider.enabled = false;
                foreach (TimetableHour cell in column.Cells) cell.gameObject.SetActive(false);
            }
            if (errorLabel == null)
            {
                errorLabel = NativeTimetableControls.Label(prefab.m_titleLabel, transform,
                    -windowWidth / 2 + 12, windowHeight / 2 - 44, message);
                errorLabel.multiLine = true;
                errorLabel.lineWidth = windowWidth - 24;
                generated.Add(errorLabel.gameObject);
            }
            NativeTimetableControls.SetText(errorLabel, message);
            errorLabel.gameObject.SetActive(true);
        }

        private void UpdateColumn(PreviewColumn column, string[][] rows, int departures, bool reset)
        {
            column.Count.gameObject.SetActive(true);
            column.Count.text = column.Caption + TimetableText.Local("　", " ") + TimetableText.Trips(departures);
            column.Text = rows;
            column.First = -1;
            NativeTimetableControls.ResizeScrollContent(column.Scroll, visibleRows * RowHeight,
                Math.Max(visibleRows, rows.Length) * RowHeight, reset);
            column.Overflow = Math.Max(0, rows.Length - visibleRows) * RowHeight;
            column.Scroll.gameObject.SetActive(column.Overflow != 0);
            column.Scroll.m_scrollArea.collider.enabled = column.Overflow != 0;
        }

        internal static int VisiblePreviewRows(int count, int logicalHeight)
        {
            return Math.Min(count, Math.Max(1, (logicalHeight - FrameHeight - 56) / RowHeight));
        }

        internal static string BuildTitle(string lineName, string dayGroup)
        {
            return TimetableText.Local("时刻表预览：", "Timetable Preview: ") + lineName + " " + dayGroup;
        }

        private void BuildColumn(TimetableDialog prefab, TimetableDialog window, string[][] rows,
            int departures, float x, int width, int minuteColumns, string caption)
        {
            var column = new PreviewColumn();
            column.Caption = caption;
            column.Count = NativeTimetableControls.Label(prefab.m_titleLabel, transform, x - width / 2, windowHeight / 2 - 36,
                caption + TimetableText.Local("　", " ") + TimetableText.Trips(departures));
            column.Text = rows;
            column.Minutes = new UILabel[visibleRows][];
            GameObject[] cells = NativeTimetableControls.PreviewRows(prefab, window, x - 7, -4, width - 14, RowHeight, visibleRows);
            column.Cells = new TimetableHour[visibleRows];
            for (int i = 0; i < visibleRows; i++)
            {
                var hour = (TimetableHour)cells[i].GetComponent(typeof(TimetableHour));
                column.Cells[i] = hour;
                hour.m_label1.transform.localPosition = new Vector3(-width / 2 + 12, 0, 0);
                hour.m_label2.transform.localPosition = new Vector3(-width / 2 + MinuteOffset, 0, 0);
                hour.m_label1.pivot = hour.m_label2.pivot = UIWidget.Pivot.Left;
                hour.m_label1.multiLine = false;
                ApplyDepartureAppearance(hour.m_label2, window.m_titleLabel.color);
                hour.m_label1.lineWidth = MinuteOffset - 14;
                column.Minutes[i] = new UILabel[minuteColumns];
                column.Minutes[i][0] = hour.m_label2;
                hour.m_label2.lineWidth = tokenWidth - 2;
                hour.m_background.color = new Color(0.3f, 0.3f, 0.3f, i % 2 == 0 ? 0.28f : 0.15f);
            }
            column.Scroll = NativeTimetableControls.PreviewScroll(prefab, window, x, -4, width,
                visibleRows * RowHeight, Math.Max(visibleRows, column.Text.Length) * RowHeight);
            column.Content = column.Scroll.m_scrollArea.transform.Find("Timetable Content Extent");
            column.Overflow = Math.Max(0, column.Text.Length - visibleRows) * RowHeight;
            if (column.Overflow == 0)
            {
                column.Scroll.gameObject.SetActive(false);
                column.Scroll.m_scrollArea.collider.enabled = false;
            }
            columns.Add(column);
        }

        private void Update()
        {
            if (errorLabel == null || !errorLabel.gameObject.activeSelf) RefreshRows();
        }

        private void RefreshRows()
        {
            foreach (PreviewColumn column in columns)
            {
                if (column.Overflow == 0 && column.First == 0) continue;
                int first = Math.Max(0, Math.Min(Math.Max(0, column.Text.Length - visibleRows),
                    (int)((column.Content.localPosition.y + column.Overflow / 2f) / RowHeight)));
                if (first == column.First) continue;
                column.First = first;
                for (int i = 0; i < visibleRows; i++)
                {
                    bool visible = first + i < column.Text.Length;
                    TimetableHour hour = column.Cells[i];
                    if (hour.gameObject.activeSelf != visible) hour.gameObject.SetActive(visible);
                    if (!visible) continue;
                    hour.m_label1.text = column.Text[first + i][0];
                    string[] tokens = column.Text[first + i][1].Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    // Keep per-token alignment and reuse labels when scrolling. Empty
                    // minute slots do not need an active widget or a font update.
                    UILabel[] labels = column.Minutes[i];
                    for (int minute = 0; minute < labels.Length; minute++)
                    {
                        UILabel label = labels[minute];
                        if (minute >= tokens.Length)
                        {
                            if (label == null) break;
                            if (label.gameObject != hour.gameObject)
                            {
                                if (label.gameObject.activeSelf) label.gameObject.SetActive(false);
                            }
                            else label.text = String.Empty;
                            continue;
                        }
                        if (label == null)
                        {
                            label = NativeTimetableControls.Label(hour.m_label2, hour.transform,
                                -columnWidth / 2 + MinuteOffset + minute * tokenWidth, 0, String.Empty);
                            label.lineWidth = tokenWidth - 2;
                            labels[minute] = label;
                        }
                        if (!label.gameObject.activeSelf) label.gameObject.SetActive(true);
                        label.text = tokens[minute];
                    }
                }
            }
        }

        internal static void ApplyDepartureAppearance(UILabel label, Color textColor)
        {
            label.lineWidth = CellWidth - 6;
            label.multiLine = false;
            label.color = textColor;
        }

        internal static string[][] BuildPreviewHourRows(Departure[] departures, int maxColumns)
        {
            var result = new List<string[]>();
            int next = 0;
            for (int hour = 0; hour < 24 || next < departures.Length; hour++)
            {
                int first = next;
                while (next < departures.Length && departures[next].Ticks / TimeSpan.TicksPerHour == hour)
                    next++;
                if (first == next)
                {
                    if (hour < 24) result.Add(new[] { hour.ToString("00", CultureInfo.InvariantCulture), String.Empty });
                    continue;
                }
                var hourly = new Departure[next - first];
                Array.Copy(departures, first, hourly, 0, hourly.Length);
                result.AddRange(BuildHourRows(hourly, maxColumns));
            }
            return result.ToArray();
        }

        internal static Departure[] OrderByDisplayDate(DaySchedule previous, DaySchedule current, DaySchedule next)
        {
            var departures = new List<Departure>();
            foreach (Departure earlier in Calendar.ExpandDay(previous, current))
                if (earlier.Ticks >= Calendar.TicksPerDay)
                    departures.Add(new Departure(current, earlier.Ticks - Calendar.TicksPerDay, earlier.PeriodIndex,
                        earlier.PreferSize, earlier.TrainConfiguration, earlier.LegacyTableIndex));
            departures.AddRange(Calendar.ExpandDay(current, next));
            departures.Sort(Calendar.CompareDepartures);
            return departures.ToArray();
        }

        internal static string[][] BuildHourRows(Departure[] departures, int maxColumns)
        {
            var result = new List<string[]>();
            long lastHour = -1;
            int usedColumns = 0;
            var minutes = new StringBuilder();
            string hourLabel = String.Empty;
            foreach (Departure departure in departures)
            {
                long hour = departure.Ticks / TimeSpan.TicksPerHour;
                var clock = new DateTime(departure.Ticks % Calendar.TicksPerDay);
                string token = clock.ToString(clock.Second == 0 ? "mm" : "mm:ss", CultureInfo.InvariantCulture);
                token += departure.PreferSize == 3 ? "L" : departure.PreferSize == 2 ? "M"
                    : departure.PreferSize == 1 ? "S" : departure.PreferSize == 4 ? "*" : String.Empty;
                bool changed = hour != lastHour;
                if (minutes.Length > 0 && (changed || usedColumns >= maxColumns))
                {
                    result.Add(new[] { hourLabel, minutes.ToString() });
                    minutes.Length = 0;
                    usedColumns = 0;
                    hourLabel = String.Empty;
                }
                if (changed) hourLabel = (hour >= 24 ? TimetableText.Local("次日", "Next ") : String.Empty) + clock.ToString("HH", CultureInfo.InvariantCulture);
                if (minutes.Length > 0) minutes.Append("  ");
                minutes.Append(token);
                usedColumns++;
                lastHour = hour;
            }
            if (minutes.Length > 0) result.Add(new[] { hourLabel, minutes.ToString() });
            return result.ToArray();
        }

        private static bool HasSeconds(Departure[] departures)
        {
            foreach (Departure departure in departures)
                if (departure.Ticks % Calendar.TicksPerMinute != 0) return true;
            return false;
        }

        internal static string FormatDeparture(long ticks)
        {
            var clock = new DateTime(ticks % Calendar.TicksPerDay);
            string result = clock.ToString(clock.Second != 0 ? "HH:mm:ss" : "HH:mm", CultureInfo.InvariantCulture);
            return result;
        }

        private void OnBusPreviewClose() { Close(); }

        internal void Close()
        {
            if (closing) return;
            closing = true;
            gameObject.SetActive(false);
            RestoreEditor();
            Object.Destroy(gameObject);
        }

        private void OnDestroy() { RestoreEditor(); }

        private void RestoreEditor()
        {
            if (Editor == null) return;
            Editor.PreviewClosed(this);
            Editor = null;
        }
    }

    public sealed class BusTimetablePreviewScroll : MonoBehaviour
    {
        internal ScrollBar Scroll;
        private void OnScroll(float delta)
        {
            if (Scroll != null && Scroll.gameObject.activeInHierarchy)
                Scroll.SendMessage("OnScroll", delta);
        }
    }

    internal static class NativeTimetableControls
    {
        // Generated from the committed integer-grid SVG by build_bus_icon.py.
        private const string AddIconPng = "iVBORw0KGgoAAAANSUhEUgAAABQAAAAUCAYAAACNiR0NAAAAaklEQVR42mNgGNJAtUfjPzqm2MC9/yv/59+zAGMQX1hB+/+ogcRHADYDiY4omGZsGGYgOoYZiNXVIAlcGgePgdgwNgPQMc6IAkkgY2wGoquBYaJjHpuBFKVDqhtIdHgNiIHYIopiAwccAAB7lj07aO6RkgAAAABJRU5ErkJggg==";
        private static UIAtlas addIconAtlas;
        private static readonly Color InactiveText = new Color(0.7f, 0.75f, 0.82f, 0.55f);

        internal static GameObject Clone(Transform source, Transform parent, float x, float y)
        {
            var clone = (GameObject)Object.Instantiate(source.gameObject);
            Transform child = clone.transform;
            child.parent = parent;
            child.localRotation = source.localRotation;
            child.localScale = source.localScale;
            child.localPosition = new Vector3(x, y, source.localPosition.z);
            return clone;
        }

        internal static void Frame(TimetableDialog window, int width, int height, string title, string closeMessage, bool bringToFront)
        {
            Transform root = window.transform;
            Transform close = root.Find("Close Button");
            Transform cover = root.Find("Cover");
            foreach (Transform child in root)
                if (child != window.m_background.transform && child != window.m_titleLabel.transform
                    && child != close && child != cover) child.gameObject.SetActive(false);

            if (width != 790 || height != 486)
            {
                Resize(window.m_background.transform, width, height);
                ResizeCollider((BoxCollider)window.collider, width, height);
                Move(window.m_titleLabel.transform, -width / 2f + 10, height / 2f - 12);
                Move(close, width / 2f - 15, height / 2f - 12);
            }
            SetText(window.m_titleLabel, title);
            window.m_titleLabel.lineWidth = width - 44;
            window.m_titleLabel.multiLine = false;
            Bind((Button)close.GetComponent(typeof(Button)), window.gameObject, closeMessage, null);
            if (bringToFront) window.BringToFront(false);
        }

        internal static void ResizeFrame(TimetableDialog window, int width, int height)
        {
            Resize(window.m_background.transform, width, height);
            ResizeCollider((BoxCollider)window.collider, width, height);
            Move(window.m_titleLabel.transform, -width / 2f + 10, height / 2f - 12);
            Move(window.transform.Find("Close Button"), width / 2f - 15, height / 2f - 12);
        }

        internal static void ResizeDialog(FloatingWindow window, UILabel title, int width, int height)
        {
            Vector3 original = window.m_background.transform.localScale;
            float topShift = (height - original.y) / 2f;
            float rightShift = (width - original.x) / 2f;
            Resize(window.m_background.transform, width, height);
            ResizeCollider((BoxCollider)window.collider, width, height);
            Vector3 titlePosition = title.transform.localPosition;
            Move(title.transform, titlePosition.x, titlePosition.y + topShift);
            Transform close = window.transform.Find("Close Button");
            if (close != null)
            {
                Vector3 position = close.localPosition;
                Move(close, position.x + rightShift, position.y + topShift);
            }
        }

        internal static Vector2 LogicalViewport(Transform transform)
        {
            // Floating windows may sit outside the UIRoot hierarchy. Measure the
            // actual camera scale in the parent's units used for window placement.
            if (transform.parent != null)
            {
                Camera camera = NGUITools.FindCameraForLayer(transform.gameObject.layer);
                if (camera != null)
                {
                    Transform parent = transform.parent;
                    Vector3 local = transform.localPosition;
                    Vector3 origin = camera.WorldToScreenPoint(parent.TransformPoint(local));
                    Vector3 right = camera.WorldToScreenPoint(parent.TransformPoint(local + Vector3.right * 100));
                    Vector3 up = camera.WorldToScreenPoint(parent.TransformPoint(local + Vector3.up * 100));
                    float width = Mathf.Abs(right.x - origin.x);
                    float height = Mathf.Abs(up.y - origin.y);
                    if (width > 0.01f && height > 0.01f)
                        return new Vector2(camera.pixelWidth * 100 / width, camera.pixelHeight * 100 / height);
                }
            }
            for (Transform parent = transform; parent != null; parent = parent.parent)
            {
                var root = (UIRoot)parent.GetComponent(typeof(UIRoot));
                if (root == null) continue;
                // UIRoot.Update also stores the applied height in automatic mode.
                int height = root.manualHeight > 0 ? root.manualHeight : Screen.height;
                return new Vector2(height * Screen.width / (float)Math.Max(1, Screen.height), height);
            }
            return new Vector2(Screen.width, Screen.height);
        }

        internal static Vector2 FooterInsets(ConfirmDialog dialog)
        {
            Transform ok = dialog.transform.Find("OK Button");
            Transform cancel = dialog.transform.Find("Cancel Button");
            Vector3 frame = dialog.m_background.transform.localScale;
            float edge = frame.x / 2f - cancel.localPosition.x - ((BoxCollider)cancel.collider).size.x / 2f;
            float bottom = frame.y / 2f + ok.localPosition.y - ((BoxCollider)ok.collider).size.y / 2f;
            return new Vector2(Mathf.Max(0, edge), Mathf.Max(0, bottom));
        }

        internal static void Place(Button button, float x, float y, int width)
        {
            Move(button.transform, x, y);
            Resize(button.spriteObject.transform, width, 24);
            ResizeCollider((BoxCollider)button.collider, width, 24);
        }

        internal static void ResizeScrollContent(ScrollBar scroll, int height, int contentHeight, bool reset)
        {
            Transform extent = scroll.m_scrollArea.transform.Find("Timetable Content Extent");
            var bounds = (BoxCollider)extent.collider;
            float oldOverflow = bounds.size.y - height;
            float position = reset || oldOverflow <= 0 ? 0
                : Mathf.Clamp01(extent.localPosition.y / oldOverflow + 0.5f);
            ResizeCollider(bounds, bounds.size.x, contentHeight);
            float overflow = contentHeight - height;
            Move(extent, extent.localPosition.x, (position - 0.5f) * overflow);
            scroll.SetScrollPos(position * overflow);
        }

        internal static UILabel Label(UILabel source, Transform parent, float x, float y, string text)
        {
            UILabel label = (UILabel)Clone(source.transform, parent, x, y).GetComponent(typeof(UILabel));
            label.pivot = UIWidget.Pivot.Left;
            SetText(label, text);
            return label;
        }

        internal static void SetText(UILabel label, string text)
        {
            var localize = (UILocalize)label.GetComponent(typeof(UILocalize));
            if (localize != null)
            {
                localize.enabled = false;
                Object.Destroy(localize);
            }
            label.supportEncoding = false;
            label.text = text;
        }

        internal static Button Push(TimetableDialog prefab, Transform parent, float x, float y, float width,
            string text, GameObject receiver, string message, object parameter)
        {
            GameObject clone = Clone(prefab.transform.Find("OK Button"), parent, x, y);
            Button button = (Button)clone.GetComponent(typeof(Button));
            UILabel caption = (UILabel)clone.GetComponentInChildren(typeof(UILabel));
            SetText(caption, text);
            caption.lineWidth = (int)width - 4;
            caption.multiLine = false;
            Resize(button.spriteObject.transform, width, 24);
            ResizeCollider((BoxCollider)button.collider, width, 24);
            Bind(button, receiver, message, parameter);
            return button;
        }

        internal static Button IconButton(TimetableDialog prefab, Transform parent, float x, float y,
            UISprite sourceIcon, GameObject receiver, string message, object parameter)
        {
            int action=(int)parameter % 4;
            if (action != 0 && sourceIcon == null) throw new ArgumentException("无法读取原生时段操作图标。");
            GameObject clone = Clone(prefab.m_preferDropdown.transform.Find("Down Button"), parent, x, y);
            var button = (Button)clone.GetComponent(typeof(Button));
            UISprite icon = FindIcon(clone, "numberedit-down");
            if (icon == null) throw new ArgumentException("无法读取原生箭头按钮。");
            if(action == 0)
            {
                icon.atlas=AddIconAtlas(icon.atlas);
                icon.spriteName="bus-period-add";
                icon.transform.localScale=new Vector3(20,20,1);
            }
            else
            {
                icon.atlas = sourceIcon.atlas;
                icon.spriteName = sourceIcon.spriteName;
                icon.transform.localScale = sourceIcon.transform.localScale;
            }
            icon.gameObject.name="Bus Period Icon";
            Move(icon.transform, 0, 0);
            Resize(button.spriteObject.transform, 28, 28);
            ResizeCollider((BoxCollider)button.collider, 28, 28);
            Bind(button, receiver, message, parameter);
            var tooltip = (Tooltip)clone.GetComponent(typeof(Tooltip));
            if (tooltip == null) tooltip = (Tooltip)clone.AddComponent(typeof(Tooltip));
            tooltip.m_tooltipText = new[] { TimetableText.Local("添加时段", "Add period"), TimetableText.Local("删除时段", "Delete period"), TimetableText.Local("上移时段", "Move period up"), TimetableText.Local("下移时段", "Move period down") }[(int)parameter % 4];
            return button;
        }

        private static UIAtlas AddIconAtlas(UIAtlas nativeAtlas)
        {
            if(addIconAtlas!=null)return addIconAtlas;
            var texture=new Texture2D(20,20,TextureFormat.ARGB32,false);
            if(!texture.LoadImage(Convert.FromBase64String(AddIconPng)))
                throw new ArgumentException("无法读取时段添加图标。");
            texture.filterMode=FilterMode.Point;
            texture.wrapMode=TextureWrapMode.Clamp;
            var material=new Material(nativeAtlas.spriteMaterial);
            material.mainTexture=texture;
            var host=new GameObject("Bus Period Icon Atlas");
            addIconAtlas=(UIAtlas)host.AddComponent(typeof(UIAtlas));
            addIconAtlas.spriteMaterial=material;
            addIconAtlas.coordinates=UIAtlas.Coordinates.Pixels;
            addIconAtlas.pixelPerfect=true;
            addIconAtlas.spriteList.Add(new UIAtlas.Sprite { name="bus-period-add",
                outer=new Rect(0,0,20,20),inner=new Rect(0,0,20,20) });
            Object.DontDestroyOnLoad(host);
            Object.DontDestroyOnLoad(texture);
            Object.DontDestroyOnLoad(material);
            return addIconAtlas;
        }

        internal static UISprite FindIcon(GameObject scope, string name)
        {
            if (scope == null) return null;
            foreach (UISprite sprite in scope.GetComponentsInChildren(typeof(UISprite), true))
                if (sprite.spriteName == name) return sprite;
            return null;
        }

        internal static Button Footer(TimetableDialog window, string name, string message)
        {
            Button button = (Button)window.transform.Find(name).GetComponent(typeof(Button));
            Bind(button, window.gameObject, message, null);
            button.gameObject.SetActive(true);
            return button;
        }

        internal static void MoveFooter(TimetableDialog window, float y)
        {
            foreach (string name in new[] { "OK Button", "Default Button", "Copy Button", "Cancel Button" })
            {
                Transform control = window.transform.Find(name);
                Move(control, control.localPosition.x, y);
            }
            Move(window.m_copyDropdown.transform, window.m_copyDropdown.transform.localPosition.x, y);
        }

        internal static void CompactLegacyHeader(TimetableDialog window)
        {
            ControlGrid grid = window.m_timetablesGrid;
            if (grid.m_controls == null) return;
            Move(grid.transform, 0, 201);
            for (int index = 0; index < grid.m_controls.Length; index++)
            {
                GameObject cell = grid.m_controls[index];
                Move(cell.transform, -325 + index * 103, 0);
                var hit = cell.collider as BoxCollider;
                if (hit != null) ResizeCollider(hit, 100, 24);
                var button = cell.GetComponent(typeof(Button)) as Button;
                if (button != null) Resize(button.spriteObject.transform, 100, 24);
                var item = cell.GetComponent(typeof(TimetableItem)) as TimetableItem;
                if (item != null)
                {
                    Resize(item.m_checkbox.spriteObject.transform, 100, 24);
                    var checkboxHit = item.m_checkbox.collider as BoxCollider;
                    if (checkboxHit != null) ResizeCollider(checkboxHit, 100, 24);
                }
            }
        }

        private static void Bind(Button button, GameObject receiver, string message, object parameter)
        {
            button.m_target = receiver;
            button.m_event = message;
            button.m_object = parameter;
            button.m_parameter = String.Empty;
        }

        internal static void Enable(Button button, bool enabled, bool selected)
        {
            button.Enabled = enabled;
            button.collider.enabled = enabled;
            button.spriteObject.color = enabled || selected ? Color.white : InactiveText;
            // Optional controls can already be hidden while their state refreshes.
            // Unity's default child lookup excludes inactive labels.
            foreach (UILabel label in button.GetComponentsInChildren(typeof(UILabel), true))
                label.color = enabled || selected ? Color.white : InactiveText;
            foreach(UISprite icon in button.GetComponentsInChildren(typeof(UISprite),true))
                if(icon.gameObject.name=="Bus Period Icon")
                    icon.color=enabled || selected ? Color.white : InactiveText;
        }

        internal static void SetDayTab(Button button, Checkbox nativeTab, bool enabled, bool selected)
        {
            UISprite sprite = button.spriteObject;
            sprite.atlas = nativeTab.spriteObject.atlas;
            button.pressedSprite = nativeTab.checkedSprite;
            button.regularSprite = selected ? nativeTab.checkedSprite : nativeTab.uncheckedSprite;
            button.hoverSprite = selected ? nativeTab.checkedSprite : nativeTab.hoverSprite;
            Enable(button, enabled, selected);
            sprite.spriteName = button.regularSprite;
            if (!enabled) return;
            Color nativeTint = selected ? nativeTab.checkedColor : nativeTab.uncheckedColor;
            sprite.color = nativeTab.colorObject == nativeTab.spriteObject ? nativeTint : nativeTab.spriteObject.color;
            if (nativeTab.colorObject is UILabel)
                ((UILabel)button.GetComponentInChildren(typeof(UILabel))).color = nativeTint;
        }

        private static TimetableDay DayPrefab(TimetableDialog prefab)
        {
            return (TimetableDay)prefab.m_dayGrid.m_prefab.GetComponent(typeof(TimetableDay));
        }

        internal static Checkbox Check(TimetableDialog prefab, Transform parent, float x, float y, GameObject receiver, string message)
        {
            GameObject clone = Clone(DayPrefab(prefab).m_checkbox.transform, parent, x, y);
            var check = (Checkbox)clone.GetComponent(typeof(Checkbox));
            check.eventReceiver = receiver;
            check.functionName = message;
            check.parameter = String.Empty;
            check.option = false;
            return check;
        }

        internal static void Enable(Checkbox check, bool enabled)
        {
            check.Enabled = enabled;
            check.collider.enabled = enabled;
            check.spriteObject.color = enabled ? Color.white : InactiveText;
        }

        internal static DropdownBox Preference(TimetableDialog prefab, Transform parent, float x, float y)
        {
            GameObject clone = Clone(prefab.m_preferDropdown.transform, parent, x, y);
            var dropdown = (DropdownBox)clone.GetComponent(typeof(DropdownBox));
            dropdown.m_listObject = null;
            dropdown.m_action = "OnBusFleet";
            dropdown.m_target = clone;
            return dropdown;
        }

        internal static void CompactTimeEdit(TimeEdit edit, int width)
        {
            Transform root = edit.transform;
            Resize(root.Find("Background"), width, 24);
            ResizeCollider((BoxCollider)edit.collider, width, 24);
            edit.m_label.lineWidth = width - 20;
            edit.m_label.multiLine = false;
            Move(edit.m_label.transform, -8, edit.m_label.transform.localPosition.y);
            foreach (string name in new[] { "Up Button", "Down Button" })
            {
                Transform arrow = root.Find(name);
                Move(arrow, width / 2f - 10, arrow.localPosition.y);
            }
        }

        internal static void CompactDropdown(DropdownBox dropdown, int width)
        {
            Transform root = dropdown.transform;
            Resize(root.Find("Background"), width, 24);
            ResizeCollider((BoxCollider)dropdown.collider, width, 24);
            Transform arrow = root.Find("Down Button");
            Move(arrow, width / 2f - 10, arrow.localPosition.y);
            dropdown.m_label.lineWidth = width - 24;
            dropdown.m_label.multiLine = false;
            var trigger = (BusTimetableDropdownPress)root.GetComponent(typeof(BusTimetableDropdownPress));
            if (trigger == null) trigger = (BusTimetableDropdownPress)root.gameObject.AddComponent(typeof(BusTimetableDropdownPress));
            trigger.Arrow = (Button)arrow.GetComponent(typeof(Button));
            trigger.Dropdown = dropdown;
        }

        internal static void HighlightPreference(DropdownBox dropdown, int selected, bool allowCustomTrain)
        {
            bool custom = allowCustomTrain || selected == 4;
            var labels = new string[4 + (custom ? 1 : 0)];
            labels[0] = Locale.Get("GUI_ITEM_ANY");
            labels[1] = Locale.Get("GUI_ITEM_Small");
            labels[2] = Locale.Get("GUI_ITEM_Medium");
            labels[3] = Locale.Get("GUI_ITEM_Large");
            if (custom) labels[4] = Locale.Get("GUI_ITEM_Custom");
            dropdown.m_options = labels;
            dropdown.SetValue(selected);
        }

        internal static void Enable(DropdownBox dropdown, bool enabled)
        {
            if (!enabled && dropdown.m_listObject != null)
            {
                Object.Destroy(dropdown.m_listObject.gameObject);
                dropdown.m_listObject = null;
            }
            var arrow = (Button)dropdown.transform.Find("Down Button").GetComponent(typeof(Button));
            arrow.Enabled = enabled;
            arrow.collider.enabled = enabled;
            dropdown.collider.enabled = enabled;
            dropdown.m_label.color = enabled ? Color.white : InactiveText;
        }

        internal static GameObject[] Grid(TimetableDialog prefab, TimetableDialog window,
            int width, int height, int columns, int rows, float x, float y)
        {
            ControlGrid grid = window.m_dayGrid;
            ConfigureGrid(prefab, window, grid, width, height, columns, rows, false);
            Move(grid.transform, x, y);
            grid.collider.enabled = false;
            return grid.m_controls;
        }

        internal static GameObject[] PeriodRows(TimetableDialog prefab, TimetableDialog window, float x, float y, int width)
        {
            GameObject area = Clone(prefab.m_dayGrid.transform, window.transform, x, y);
            area.name = "Timetable Direction";
            var grid = (ControlGrid)area.GetComponent(typeof(ControlGrid));
            ConfigureGrid(prefab, window, grid, width, 28, 1, Calendar.MaxPeriods, false);
            grid.collider.enabled = false;
            return grid.m_controls;
        }

        internal static GameObject[] PreviewRows(TimetableDialog prefab, TimetableDialog window, float x, float y,
            int width, int height, int rows)
        {
            GameObject area = Clone(prefab.m_dayGrid.transform, window.transform, x, y);
            var grid = (ControlGrid)area.GetComponent(typeof(ControlGrid));
            ConfigureGrid(prefab, window, grid, width, height, 1, rows, false);
            grid.collider.enabled = false;
            return grid.m_controls;
        }

        internal static ScrollBar PreviewScroll(TimetableDialog prefab, TimetableDialog window, float x, float y,
            int width, int height, int contentHeight)
        {
            var area = new GameObject("Timetable Preview Scroll Area");
            area.layer = window.gameObject.layer;
            area.transform.parent = window.transform;
            area.transform.localPosition = new Vector3(x, y, 0);
            area.transform.localScale = Vector3.one;
            var hit = (BoxCollider)area.AddComponent(typeof(BoxCollider));
            hit.size = new Vector3(width, height, 1);
            hit.center = new Vector3(0, 0, -0.1f);
            var extent = new GameObject("Timetable Content Extent");
            extent.layer = area.layer;
            extent.transform.parent = area.transform;
            extent.transform.localPosition = new Vector3(0, (height - contentHeight) / 2f, 0);
            extent.transform.localScale = Vector3.one;
            var bounds = (BoxCollider)extent.AddComponent(typeof(BoxCollider));
            bounds.size = new Vector3(width, contentHeight, 1);
            bounds.enabled = false;
            Transform list = prefab.m_preferDropdown.m_listPrefab.transform;
            GameObject clone = Clone(list.Find("Scroll Bar"), area.transform, width / 2f - 5, 0);
            var scroll = (ScrollBar)clone.GetComponent(typeof(ScrollBar));
            scroll.m_scrollArea = area;
            scroll.m_scrollBar = clone.transform.Find("Handle Image").gameObject;
            ((Button)clone.GetComponent(typeof(Button))).m_target = null;
            Resize(clone.transform.Find("Background"), 12, height);
            scroll.SetScrollPos(0);
            var barHit = scroll.collider as BoxCollider;
            if (barHit != null) ResizeCollider(barHit, 12, height);
            foreach (UIWidget widget in clone.GetComponentsInChildren(typeof(UIWidget)))
                widget.depth = window.m_background.depth + 4;
            Vector3 bar = scroll.m_scrollBar.transform.localScale;
            scroll.m_scrollBar.transform.localScale = new Vector3(8, bar.y, bar.z);
            scroll.m_scrollBar.transform.localPosition = Vector3.zero;
            var wheel = (BusTimetablePreviewScroll)area.AddComponent(typeof(BusTimetablePreviewScroll));
            wheel.Scroll = scroll;
            return scroll;
        }

        internal static void PeriodAppearance(TimetableHour hour, bool active)
        {
            hour.m_background.color = active ? new Color(0.3f, 0.3f, 0.3f, 0.5f)
                : new Color(0.12f, 0.12f, 0.12f, 0.7f);
        }

        internal static void LayerPeriod(GameObject row, int backgroundDepth)
        {
            var hour = (TimetableHour)row.GetComponent(typeof(TimetableHour));
            Component[] widgets = row.GetComponentsInChildren(typeof(UIWidget));
            int minimum = Int32.MaxValue;
            foreach (UIWidget widget in widgets)
                if (widget != hour.m_background && !(widget is UILabel))
                    minimum = Math.Min(minimum, widget.depth);
            int highest = backgroundDepth + 2;
            foreach (UIWidget widget in widgets)
            {
                if (widget == hour.m_background) widget.depth = backgroundDepth + 1;
                else if (!(widget is UILabel))
                {
                    // Retain native icon-over-button ordering. Flattening the
                    // sprites to one depth hides arrows and checkbox marks.
                    widget.depth = backgroundDepth + 2 + widget.depth - minimum;
                    highest = Math.Max(highest, widget.depth);
                }
            }
            foreach (UIWidget widget in widgets)
                if (widget is UILabel) widget.depth = highest + 1;
        }

        private static void ConfigureGrid(TimetableDialog prefab, TimetableDialog window, ControlGrid grid,
            int width, int height, int columns, int rows, bool rowHits)
        {
            GameObject holder = new GameObject("Native Timetable Cell Template");
            holder.SetActive(false);
            holder.transform.parent = window.transform;
            holder.layer = window.gameObject.layer;
            GameObject template = Clone(DayPrefab(prefab).m_hourGrid.m_prefab.transform, holder.transform, 0, 0);
            var hit = (BoxCollider)template.collider;
            ResizeCollider(hit, width, height);
            SetHitDepth(hit, 0.02f);
            hit.enabled = rowHits;
            var hour = (TimetableHour)template.GetComponent(typeof(TimetableHour));
            Resize(hour.m_background.transform, width - 2, height - 2);
            hour.m_background.depth = window.m_background.depth + 1;
            PeriodAppearance(hour, false);
            hour.m_label1.depth = window.m_background.depth + 3;
            hour.m_label2.depth = window.m_background.depth + 3;
            SetText(hour.m_label1, String.Empty);
            SetText(hour.m_label2, String.Empty);

            grid.m_prefab = template;
            grid.m_controls = null;
            grid.m_number = rows * columns;
            grid.m_minColumns = grid.m_maxColumns = columns;
            grid.m_minRows = grid.m_maxRows = rows;
            grid.m_horizontalSpace = grid.m_verticalSpace = grid.m_topOffset = grid.m_bottomOffset = 0;
            grid.m_autoResize = null;
            grid.m_pivot = UIWidget.Pivot.Center;
            grid.gameObject.SetActive(true);
            grid.Refresh();
        }

        internal static void Move(Transform transform, float x, float y)
        {
            transform.localPosition = new Vector3(x, y, transform.localPosition.z);
        }

        private static void Resize(Transform transform, float width, float height)
        {
            transform.localScale = new Vector3(width, height, transform.localScale.z);
        }

        private static void ResizeCollider(BoxCollider collider, float width, float height)
        {
            collider.size = new Vector3(width, height, collider.size.z);
        }

        internal static void PrioritizeDialogHits(Transform root)
        {
            // NGUI chooses the closest physical hit, independently of widget draw depth.
            // Keep the frame and its cover behind cells, inputs, and nested arrows.
            foreach (BoxCollider hit in root.GetComponentsInChildren(typeof(BoxCollider), true))
            {
                if (hit.transform == root) continue;
                int level = 0;
                for (Transform part = hit.transform; part != root; part = part.parent) level++;
                bool cover = hit.transform.parent == root && hit.name == "Cover";
                Vector3 center = hit.center;
                Vector3 inFrame = root.InverseTransformPoint(hit.transform.TransformPoint(center));
                inFrame.z = cover ? 0.25f : -0.2f * level;
                hit.center = hit.transform.InverseTransformPoint(root.TransformPoint(inFrame));
                hit.size = new Vector3(hit.size.x, hit.size.y, 0);
            }
        }

        private static void SetHitDepth(BoxCollider collider, float z)
        {
            Vector3 center = collider.center;
            center.z = z;
            collider.center = center;
        }
    }
}
