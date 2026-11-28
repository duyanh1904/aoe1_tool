using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace AoeUnitTool
{
    class UnitItem
    {
        public int Id;
        public string Text;
        public override string ToString() { return Text; }
    }

    /// <summary>A pending change to the scenario (applied when saving).</summary>
    class Batch
    {
        public string Label;
        public int List;                                         // 0..7
        public List<ScnUnit> Added = new List<ScnUnit>();
        public HashSet<ScnUnit> Removed = new HashSet<ScnUnit>();
        public override string ToString() { return Label; }
    }

    class MainForm : Form
    {
        readonly string gameDir;
        DatFile dat;
        ScenarioFile scn;
        readonly List<Batch> batches = new List<Batch>();
        List<PointF> preview = new List<PointF>();
        readonly Dictionary<int, DatUnit> infoCache = new Dictionary<int, DatUnit>();

        // ---- scenario tab
        MapView map;
        Label lblFile, lblCounts, lblUnitInfo, lblRegion, lblResult;
        ComboBox cbPlayer, cbDir, cbView, cbRot;
        CheckBox chkFlip, chkAllTypes, chkWater, chkRemoveOnlyType, chkReveal;
        bool syncingReveal;
        TextBox tbSearch;
        ListBox lbUnits, lbBatches;
        NumericUpDown nudCount, nudSpacing;
        RadioButton rbDense, rbPoint, rbRect;
        ToolStripStatusLabel stHover, stMain;

        // ---- dat tab
        Label lblDatFile, lblDatInfo;
        TextBox tbDatSearch, tbName, tbAttacks, tbArmours;
        NumericUpDown numAtkMelee, numAtkPierce, numArmMelee, numArmPierce;
        ListBox lbDat;
        ComboBox cbModelFrom;
        CheckBox chkHide;
        CheckBox chkKeepCorpses;                          // global config: corpses never decay
        bool syncingCorpses;
        readonly List<Field> fields = new List<Field>();
        DatUnit editing;
        int editingId = -1;
        bool datDirty;                                   // in-memory empires.dat differs from the file on disk
        HashSet<int> savedIds = new HashSet<int>();      // unit ids that exist in the empires.dat on disk
        TextBox tbDisplay;
        TabPage tpDatPage;

        static readonly string[] PlayerNames = { "P1 - Xanh dương", "P2 - Đỏ", "P3 - Vàng", "P4 - Nâu", "P5 - Cam", "P6 - Xanh lá", "P7 - Xám", "P8 - Xanh ngọc" };

        public MainForm(string gameDir)
        {
            this.gameDir = gameDir;
            Text = "AoE Unit Tool - tạo quân hàng loạt & sửa chỉ số quân (Rise of Rome)";
            Width = 1360; Height = 860;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9f);

            var tabs = new TabControl { Dock = DockStyle.Fill };
            var tpScn = new TabPage("1. Tạo quân trong Scenario");
            var tpDat = new TabPage("2. Chỉ số quân / Tạo quân mới (empires.dat)");
            tpDatPage = tpDat;
            tabs.TabPages.Add(tpScn);
            tabs.TabPages.Add(tpDat);
            BuildScenarioTab(tpScn);
            BuildDatTab(tpDat);
            var tpAi = new TabPage("3. Tính cách máy (AI)");
            tabs.TabPages.Add(tpAi);
            BuildAiTab(tpAi);
            var tpSel = new TabPage("4. Số quân chọn cùng lúc");
            tabs.TabPages.Add(tpSel);
            BuildSelectTab(tpSel);

            var ss = new StatusStrip();
            stMain = new ToolStripStatusLabel { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
            stHover = new ToolStripStatusLabel { AutoSize = true };
            ss.Items.Add(stMain);
            ss.Items.Add(stHover);
            Controls.Add(tabs);
            Controls.Add(ss);

            Lang.Init(gameDir);
            string datPath = Path.Combine(gameDir, "data2", "empires.dat");
            if (File.Exists(datPath)) LoadDat(datPath);
            else stMain.Text = "Không thấy data2\\empires.dat - hãy mở file empires.dat ở tab 2.";
            Shown += delegate { if (StartupFile != null) LoadScenario(StartupFile); };
#if GUITEST
            Shown += delegate
            {
                tabs.SelectedIndex = 1; tbDatSearch.Text = "[371]"; if (lbDat.Items.Count > 0) lbDat.SelectedIndex = 0;
                var log = new System.Text.StringBuilder();
                log.AppendLine("loaded: atkM=" + numAtkMelee.Value + " atkP=" + numAtkPierce.Value + " armM=" + numArmMelee.Value + " armP=" + numArmPierce.Value + " | " + tbAttacks.Text + " | " + tbArmours.Text);
                Func<string> st = () => { var u = dat.Get(371); return "dat371 hp=" + u.HP + " atk=" + PairsToText(u.Attacks) + " arm=" + PairsToText(u.Armours) + " dirty=" + datDirty; };
                // A: value set, Apply
                numAtkMelee.Value = 25; ApplyDat();
                log.AppendLine("A value+Apply: " + st());
                // B: user types into the number box (text not yet committed) and Apply runs
                numAtkMelee.Focus(); numAtkMelee.Text = "30"; ApplyDat();
                log.AppendLine("B typed+Apply: " + st() + " box=" + numAtkMelee.Value);
                // C: user types HP, then goes straight to Save (simulated: is anything pending?)
                var hpBox = fields.First(f => f.Label == "Máu (HP)").Box;
                hpBox.Value = 999; numArmMelee.Value = 20;
                log.AppendLine("C edited, not applied: " + st() + "  unapplied=" + HasUnappliedEdits());
                tbDatSearch.Text = "swords";   // list refresh must not wipe the boxes
                log.AppendLine("D after search: armM box=" + numArmMelee.Value + " hp box=" + hpBox.Value + " editing=" + editingId + " unapplied=" + HasUnappliedEdits());
                // E: no false "unapplied" right after showing any unit
                var fp = new List<int>();
                foreach (int id in dat.AllIds()) { if (dat.Get(id) == null) continue; ShowDatUnit(id); if (HasUnappliedEdits()) fp.Add(id); }
                log.AppendLine("E false positives: " + fp.Count + " " + string.Join(",", fp.Take(20)) + " of " + dat.AllIds().Count());
                File.WriteAllText(Path.Combine(Path.GetTempPath(), "aoe_guitest.txt"), log.ToString());
                Environment.Exit(0);   // never save in the test build
            };
#endif
        }

        public string StartupFile;

        // =====================================================================================
        // Layout helpers
        // =====================================================================================

        static Label Header(string t)
        {
            return new Label { Text = t, UseMnemonic = false, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), AutoSize = false, Height = 22, TextAlign = ContentAlignment.BottomLeft };
        }

        class Stack
        {
            readonly Control parent;
            public int Y = 8;
            readonly int width;
            public Stack(Control p, int width) { parent = p; this.width = width; }
            public T Add<T>(T c, int h) where T : Control
            {
                c.Left = 8; c.Top = Y; c.Width = width; c.Height = h;
                parent.Controls.Add(c);
                Y += h + 4;
                return c;
            }
            public T Row<T>(string label, T c, int h, int labelW) where T : Control
            {
                var l = new Label { Text = label, Left = 8, Top = Y + 3, Width = labelW, Height = h };
                parent.Controls.Add(l);
                c.Left = 8 + labelW; c.Top = Y; c.Width = width - labelW; c.Height = h;
                parent.Controls.Add(c);
                Y += h + 4;
                return c;
            }
        }

        static NumericUpDown Num(decimal min, decimal max, int dec, decimal val)
        {
            var n = new NumericUpDown { Minimum = min, Maximum = max, DecimalPlaces = dec, Increment = dec > 0 ? 0.1m : 1m };
            n.Value = Math.Max(min, Math.Min(max, val));
            return n;
        }

        // =====================================================================================
        // Tab 1: scenario
        // =====================================================================================

        void BuildScenarioTab(TabPage tp)
        {
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 36, Padding = new Padding(4), WrapContents = false };
            var bOpen = new Button { Text = "Mở scenario...", Width = 120, Height = 26 };
            var bSave = new Button { Text = "Lưu", Width = 150, Height = 26 };
            bOpen.Click += delegate { OpenScenario(); };
            bSave.Click += delegate { SaveScenario(); };
            lblFile = new Label { Text = "(chưa mở file)", AutoSize = true, Padding = new Padding(6, 6, 20, 0) };
            cbView = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140 };
            cbView.Items.AddRange(new object[] { "Nhìn chéo (như game)", "Nhìn thẳng" });
            cbView.SelectedIndex = 0;
            cbRot = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 70 };
            cbRot.Items.AddRange(new object[] { "0°", "90°", "180°", "270°" });
            cbRot.SelectedIndex = 0;
            chkFlip = new CheckBox { Text = "Lật", AutoSize = true, Padding = new Padding(4, 4, 0, 0) };
            var bFit = new Button { Text = "Vừa khung", Width = 80, Height = 26 };
            EventHandler viewChanged = delegate
            {
                map.Iso = cbView.SelectedIndex == 0;
                map.Rot = cbRot.SelectedIndex;
                map.Flip = chkFlip.Checked;
                map.RebuildTerrain(true);
                UpdateRegionLabel();
            };
            cbView.SelectedIndexChanged += viewChanged;
            cbRot.SelectedIndexChanged += viewChanged;
            chkFlip.CheckedChanged += viewChanged;
            bFit.Click += delegate { map.FitToView(); };
            top.Controls.AddRange(new Control[] { bOpen, bSave, lblFile, new Label { Text = "Góc nhìn:", AutoSize = true, Padding = new Padding(0, 6, 0, 0) }, cbView, cbRot, chkFlip, bFit });

            var right = new Panel { Dock = DockStyle.Right, Width = 360, AutoScroll = true, BorderStyle = BorderStyle.FixedSingle };
            map = new MapView { Dock = DockStyle.Fill };
            map.SelectionChanged += delegate { OnSelectionChanged(); };
            map.HoverTile += OnHover;

            tp.Controls.Add(map);
            tp.Controls.Add(right);
            tp.Controls.Add(top);

            var s = new Stack(right, 320);
            s.Add(Header("1. Người chơi nhận quân"), 22);
            cbPlayer = s.Add(new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }, 24);
            cbPlayer.Items.AddRange(PlayerNames);
            cbPlayer.SelectedIndex = 0;
            cbPlayer.SelectedIndexChanged += delegate { if (rbDense.Checked) UpdateDense(); UpdateRegionLabel(); SyncReveal(); };
            lblCounts = s.Add(new Label { ForeColor = Color.DimGray }, 34);

            s.Add(Header("2. Loại quân (gõ tên để tìm)"), 22);
            tbSearch = s.Add(new TextBox(), 24);
            tbSearch.TextChanged += delegate { FillUnitList(); };
            lbUnits = s.Add(new ListBox { IntegralHeight = false }, 170);
            lbUnits.SelectedIndexChanged += delegate { OnUnitSelected(); };
            chkAllTypes = s.Add(new CheckBox { Text = "Hiện cả nhà, cây, vật thể (không chỉ quân)" }, 22);
            chkAllTypes.CheckedChanged += delegate { FillUnitList(); };
            lblUnitInfo = s.Add(new Label { ForeColor = Color.DimGray }, 34);

            s.Add(Header("3. Số lượng và cách xếp"), 22);
            nudCount = s.Row("Số lượng:", Num(1, 20000, 0, 500), 24, 120);
            nudSpacing = s.Row("Khoảng cách (ô):", Num(0.3m, 10, 2, 1), 24, 120);
            nudSpacing.Increment = 0.1m;
            cbDir = s.Row("Hướng quay:", new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }, 24, 120);
            cbDir.Items.AddRange(new object[] { "Hướng 1", "Hướng 2", "Hướng 3", "Hướng 4", "Hướng 5", "Hướng 6", "Hướng 7", "Hướng 8", "Ngẫu nhiên" });
            cbDir.SelectedIndex = 0;
            chkWater = s.Add(new CheckBox { Text = "Đặt trên nước (cho thuyền)" }, 22);

            s.Add(Header("4. Vùng đặt quân"), 22);
            rbDense = s.Add(new RadioButton { Text = "Quanh chỗ người chơi đông quân nhất", Checked = true }, 22);
            rbPoint = s.Add(new RadioButton { Text = "Quanh điểm click trên bản đồ" }, 22);
            rbRect = s.Add(new RadioButton { Text = "Trong vùng kéo chuột trên bản đồ" }, 22);
            foreach (var rb in new[] { rbDense, rbPoint, rbRect })
                rb.CheckedChanged += delegate { if (rbDense.Checked) UpdateDense(); else map.HasCenter = false; map.Invalidate(); UpdateRegionLabel(); };
            lblRegion = s.Add(new Label { ForeColor = Color.DarkBlue }, 34);

            var bPrev = s.Add(new Button { Text = "Xem trước trên bản đồ" }, 28);
            var bAdd = s.Add(new Button { Text = "✚ Thêm vào danh sách thay đổi", Font = new Font("Segoe UI", 9f, FontStyle.Bold) }, 30);
            bPrev.Click += delegate { DoPreview(); };
            bAdd.Click += delegate { CommitAdd(); };
            lblResult = s.Add(new Label { ForeColor = Color.DarkGreen }, 34);

            s.Add(Header("Xóa quân"), 22);
            chkRemoveOnlyType = s.Add(new CheckBox { Text = "Chỉ xóa loại quân đang chọn ở mục 2", Checked = true }, 22);
            var bRemove = s.Add(new Button { Text = "✖ Xóa quân của người chơi (mục 1) trong vùng kéo chọn" }, 28);
            bRemove.Click += delegate { CommitRemove(); };

            s.Add(Header("Làm sáng bản đồ"), 22);
            chkReveal = s.Add(new CheckBox { Text = "☀ Làm sáng TOÀN BỘ bản đồ cho người chơi ở mục 1 (thấy hết, không sương mù)", Font = new Font("Segoe UI", 9f, FontStyle.Bold) }, 36);
            chkReveal.CheckedChanged += delegate { ToggleReveal(); };
            s.Add(new Label { ForeColor = Color.DimGray, Text = "Đặt lưới vật thể tàng hình \"Map Revealer\" (tầm nhìn " + DatFile.RevealerLos + " ô) phủ kín bản đồ. Bỏ dấu = gỡ ra. Cần lưu file mới (và empires.dat nếu được hỏi)." }, 46);

            s.Add(Header("Danh sách thay đổi (chưa lưu)"), 22);
            lbBatches = s.Add(new ListBox { IntegralHeight = false }, 110);
            var bUndo = s.Add(new Button { Text = "Bỏ mục đã chọn" }, 26);
            bUndo.Click += delegate
            {
                if (lbBatches.SelectedItem == null) return;
                batches.Remove((Batch)lbBatches.SelectedItem);
                RefreshBatches();
            };
            s.Add(new Label
            {
                ForeColor = Color.DimGray,
                Text = "Chuột trái kéo: chọn vùng · Click: chọn điểm\nChuột phải / giữa kéo: di chuyển bản đồ\nLăn chuột: phóng to / thu nhỏ\nXoay / Lật để giống bản đồ nhỏ trong game.\nFile gốc không bị sửa, luôn lưu ra file mới."
            }, 80);
        }

        int SelPlayer { get { return cbPlayer.SelectedIndex; } }

        DatUnit Info(int type)
        {
            DatUnit u;
            if (infoCache.TryGetValue(type, out u)) return u;
            u = dat == null ? null : dat.Get(type);
            infoCache[type] = u;
            return u;
        }

        string UnitName(int type)
        {
            var u = Info(type);
            return u == null ? "#" + type : u.DisplayName;
        }

        bool IsSoldier(int type)
        {
            var u = Info(type);
            return u != null && u.Type == 70 && type != 83 && type != 293;
        }

        void OpenScenario()
        {
            if (batches.Count > 0 && MessageBox.Show("Có thay đổi chưa lưu, vẫn mở file khác?", "Xác nhận", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            using (var ofd = new OpenFileDialog())
            {
                ofd.Filter = "Scenario AoE (*.scx;*.scn)|*.scx;*.scn|Tất cả|*.*";
                string dir = Path.Combine(gameDir, "scenario");
                if (Directory.Exists(dir)) ofd.InitialDirectory = dir;
                if (ofd.ShowDialog(this) != DialogResult.OK) return;
                LoadScenario(ofd.FileName);
            }
        }

        void LoadScenario(string path)
        {
            try
            {
                Cursor = Cursors.WaitCursor;
                ShowScenario(ScenarioFile.Load(path));
                stMain.Text = "Đã mở " + path + " - tổng " + scn.Lists.Sum(l => l.Count) + " đơn vị.";
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Không mở được file:\n" + ex.Message, "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally { Cursor = Cursors.Default; }
        }

        void ShowScenario(ScenarioFile scenario)
        {
            scn = scenario;
            batches.Clear();
            preview.Clear();
            map.Scn = scn;
            map.HasPoint = false;
            map.RebuildTerrain(true);
            lblFile.Text = Path.GetFileName(scn.Path) + "  (" + scn.W + "x" + scn.H + ")";
            RefreshBatches();
            if (rbDense.Checked) UpdateDense();
        }

        /// <summary>Current units per list = file units - pending removals + pending additions.</summary>
        List<ScnUnit>[] CurrentLists()
        {
            var removed = new HashSet<ScnUnit>();
            foreach (var b in batches) removed.UnionWith(b.Removed);
            var res = new List<ScnUnit>[8];
            for (int l = 0; l < 8; l++)
            {
                res[l] = scn.Lists[l].Where(u => !removed.Contains(u)).ToList();
                foreach (var b in batches) if (b.List == l) res[l].AddRange(b.Added);
            }
            return res;
        }

        void RefreshBatches()
        {
            lbBatches.Items.Clear();
            foreach (var b in batches) lbBatches.Items.Add(b);
            map.Units.Clear();
            map.Preview.Clear();
            preview.Clear();
            if (scn == null) { map.Invalidate(); return; }
            var lists = CurrentLists();
            for (int l = 0; l < 8; l++) foreach (var u in lists[l]) map.Units.Add(new DrawUnit(l, u.X, u.Y));
            var parts = new List<string>();
            for (int l = 0; l < 8; l++) if (lists[l].Count > 0) parts.Add("P" + (l + 1) + ": " + lists[l].Count);
            lblCounts.Text = "Số đơn vị hiện có - " + string.Join(", ", parts);
            map.Invalidate();
            SyncReveal();
        }

        // ---- "light up the whole map": grid of invisible Map Revealer objects owned by the player

        /// <summary>Checkbox = the selected player currently (file + pending changes) has map revealers.</summary>
        void SyncReveal()
        {
            if (chkReveal == null) return;
            int rid = dat == null ? -1 : dat.FindRevealer();
            syncingReveal = true;
            chkReveal.Checked = scn != null && rid >= 0 && CurrentLists()[SelPlayer].Any(u => u.Type == rid);
            syncingReveal = false;
        }

        void ToggleReveal()
        {
            if (syncingReveal) return;
            if (scn == null || dat == null) { MessageBox.Show(this, "Hãy mở scenario trước."); SyncReveal(); return; }
            int p = SelPlayer;
            if (chkReveal.Checked)
            {
                int rid = dat.FindRevealer();
                if (rid < 0)
                {
                    try
                    {
                        rid = dat.CreateRevealer();
                        SetDisplayName(rid, "Map Revealer");
                    }
                    catch (Exception ex) { MessageBox.Show(this, ex.Message, "Lỗi"); SyncReveal(); return; }
                    infoCache.Clear();
                    SetDirty(true);
                    FillDatList();
                    FillUnitList();
                }
                var b = new Batch { List = p };
                foreach (var pt in RevealerGrid()) b.Added.Add(ScnUnit.Make(pt.X, pt.Y, rid, 0));
                b.Label = "☀ Làm sáng bản đồ (" + b.Added.Count + " Map Revealer) → P" + (p + 1);
                batches.Add(b);
                RefreshBatches();
                stMain.Text = "Đã thêm " + b.Label + ". Bấm \"Lưu\" để ghi file" + (savedIds.Contains(rid) ? "." : " (sẽ được hỏi lưu empires.dat vì Map Revealer là unit mới).");
            }
            else
            {
                int rid = dat.FindRevealer();
                if (rid < 0) { SyncReveal(); return; }
                // pending "light up" batches of this player: just drop them
                batches.RemoveAll(b => b.List == p && b.Added.Count > 0 && b.Removed.Count == 0 && b.Added.All(u => u.Type == rid));
                // revealers already in the file: remove them
                var already = new HashSet<ScnUnit>(batches.SelectMany(b => b.Removed));
                var rm = new Batch { List = p };
                foreach (var u in scn.Lists[p]) if (u.Type == rid && !already.Contains(u)) rm.Removed.Add(u);
                if (rm.Removed.Count > 0)
                {
                    rm.Label = "☀ Bỏ làm sáng bản đồ (−" + rm.Removed.Count + " Map Revealer) của P" + (p + 1);
                    batches.Add(rm);
                }
                RefreshBatches();
                stMain.Text = "Đã bỏ làm sáng bản đồ cho P" + (p + 1) + ".";
            }
        }

        /// <summary>Grid covering the whole map with circles of radius RevealerLos (step &lt; r*sqrt2), nudged off water when possible.</summary>
        List<PointF> RevealerGrid()
        {
            float step = (float)Math.Floor(DatFile.RevealerLos * 1.25);   // 16 -> 20 (full cover needs <= 22.6)
            var res = new List<PointF>();
            for (float y = step / 2; y < scn.H + step / 2 - 1; y += step)
                for (float x = step / 2; x < scn.W + step / 2 - 1; x += step)
                {
                    int cx = Math.Min(scn.W - 1, (int)x), cy = Math.Min(scn.H - 1, (int)y);
                    int bx = cx, by = cy;
                    bool found = !Terrain.IsWater(scn.Terrain(cx, cy));
                    for (int r = 1; r <= 6 && !found; r++)
                        for (int dy = -r; dy <= r && !found; dy++)
                            for (int dx = -r; dx <= r && !found; dx++)
                            {
                                int tx = cx + dx, ty = cy + dy;
                                if (tx < 0 || ty < 0 || tx >= scn.W || ty >= scn.H || Terrain.IsWater(scn.Terrain(tx, ty))) continue;
                                bx = tx; by = ty; found = true;
                            }
                    res.Add(new PointF(bx + 0.5f, by + 0.5f));
                }
            return res;
        }

        void FillUnitList()
        {
            if (dat == null) return;
            var sel = lbUnits.SelectedItem as UnitItem;
            string q = tbSearch.Text.Trim().ToLowerInvariant();
            lbUnits.BeginUpdate();
            lbUnits.Items.Clear();
            foreach (int id in dat.AllIds())
            {
                var u = dat.Get(id);
                if (u == null) continue;
                if (!chkAllTypes.Checked && u.Type != 70) continue;
                string disp = u.DisplayName;
                string text = disp + "   [" + id + "]" + (disp != u.Name ? "  " + u.Name : "");
                if (q.Length > 0 && !text.ToLowerInvariant().Contains(q)) continue;
                lbUnits.Items.Add(new UnitItem { Id = id, Text = text });
            }
            lbUnits.EndUpdate();
            if (sel != null)
                foreach (UnitItem it in lbUnits.Items) if (it.Id == sel.Id) { lbUnits.SelectedItem = it; break; }
        }

        void OnUnitSelected()
        {
            var it = lbUnits.SelectedItem as UnitItem;
            if (it == null) { lblUnitInfo.Text = ""; return; }
            var u = Info(it.Id);
            lblUnitInfo.Text = string.Format("ID {0} · HP {1} · bán kính {2:0.##} · {3}", it.Id, u.HP, Math.Max(u.SizeX, u.SizeY),
                u.Type == 80 ? "công trình" : u.Type == 70 ? "quân" : "loại " + u.Type);
            decimal min = (decimal)Math.Round(Math.Max(u.SizeX, u.SizeY) * 2 + 0.05, 2);
            if (nudSpacing.Value < min) nudSpacing.Value = Math.Min(nudSpacing.Maximum, Math.Max(nudSpacing.Minimum, min));
            if (u.Type == 80 && nudSpacing.Value < 1) nudSpacing.Value = 1;
        }

        void OnSelectionChanged()
        {
            if (map.HasPoint && !rbPoint.Checked) rbPoint.Checked = true;
            else if (!map.SelBmp.IsEmpty && !rbRect.Checked) rbRect.Checked = true;
            UpdateRegionLabel();
        }

        void UpdateDense()
        {
            if (scn == null) return;
            var lists = CurrentLists();
            var pts = lists[SelPlayer].Where(u => IsSoldier(u.Type)).Select(u => new PointF(u.X, u.Y)).ToList();
            if (pts.Count == 0) pts = lists[SelPlayer].Select(u => new PointF(u.X, u.Y)).ToList();
            if (pts.Count == 0) { map.HasCenter = false; map.Invalidate(); return; }
            int best;
            map.CenterTile = Placement.Densest(pts, scn.W, scn.H, out best);
            map.HasCenter = true;
            map.Invalidate();
        }

        void UpdateRegionLabel()
        {
            if (scn == null) { lblRegion.Text = ""; return; }
            if (rbDense.Checked)
                lblRegion.Text = map.HasCenter ? string.Format("Tâm (dấu tím): x={0:0}, y={1:0}", map.CenterTile.X, map.CenterTile.Y) : "Người chơi này chưa có quân nào.";
            else if (rbPoint.Checked)
                lblRegion.Text = map.HasPoint ? string.Format("Điểm (dấu đỏ): x={0:0.#}, y={1:0.#}", map.PointTile.X, map.PointTile.Y) : "Hãy click 1 điểm trên bản đồ.";
            else
                lblRegion.Text = map.SelBmp.IsEmpty ? "Hãy giữ chuột trái và kéo để chọn vùng." : "Đã chọn vùng (khung vàng).";
        }

        void OnHover(float x, float y, bool inside)
        {
            if (!inside) { stHover.Text = ""; return; }
            int tx = (int)x, ty = (int)y;
            string t = string.Format("x={0:0.0} y={1:0.0} · {2} · độ cao {3}", x, y, Terrain.Name(scn.Terrain(tx, ty)), scn.Elev(tx, ty));
            float bestD = 0.6f * 0.6f;
            string near = null;
            var lists = CurrentLists();
            for (int l = 0; l < 8; l++)
                foreach (var u in lists[l])
                {
                    float dx = u.X - x, dy = u.Y - y, d = dx * dx + dy * dy;
                    if (d < bestD) { bestD = d; near = "P" + (l + 1) + " " + UnitName(u.Type) + " [" + u.Type + "]"; }
                }
            stHover.Text = t + (near != null ? " · " + near : "");
        }

        bool ComputePositions(out List<PointF> pos, out string err)
        {
            pos = null; err = null;
            if (scn == null) { err = "Chưa mở scenario."; return false; }
            var it = lbUnits.SelectedItem as UnitItem;
            if (it == null) { err = "Hãy chọn loại quân ở mục 2."; return false; }
            var nu = Info(it.Id);
            float rn = Math.Max(0.1f, Math.Max(nu.SizeX, nu.SizeY));
            float spacing = (float)nudSpacing.Value;
            if (spacing < 2 * rn) spacing = 2 * rn + 0.05f;

            var obs = new List<Obs>();
            var lists = CurrentLists();
            foreach (var l in lists)
                foreach (var u in l)
                {
                    var inf = Info(u.Type);
                    float rx = inf == null ? 0.5f : Math.Max(0.1f, inf.SizeX), ry = inf == null ? 0.5f : Math.Max(0.1f, inf.SizeY);
                    bool box = inf == null || inf.Type == 80 || inf.Type == 90 || inf.Type == 10;
                    obs.Add(new Obs { X = u.X, Y = u.Y, Rx = rx, Ry = ry, Box = box });
                }

            PointF center;
            Func<float, float, bool> region = null;
            float maxDist = 0;
            if (rbRect.Checked)
            {
                if (map.SelBmp.IsEmpty) { err = "Hãy kéo chuột để chọn vùng trên bản đồ."; return false; }
                if (!map.SelectionCenter(out center)) center = new PointF(scn.W / 2f, scn.H / 2f);
                region = map.InSelection;
            }
            else if (rbPoint.Checked)
            {
                if (!map.HasPoint) { err = "Hãy click chọn 1 điểm trên bản đồ."; return false; }
                center = map.PointTile;
                maxDist = 120;
            }
            else
            {
                if (!map.HasCenter) UpdateDense();
                if (!map.HasCenter) { err = "Người chơi này chưa có quân, hãy chọn điểm hoặc vùng."; return false; }
                center = map.CenterTile;
                maxDist = 120;
            }
            Cursor = Cursors.WaitCursor;
            pos = Placement.Compute(scn, obs, rn, spacing, region, center, maxDist, (int)nudCount.Value, chkWater.Checked);
            Cursor = Cursors.Default;
            return true;
        }

        void DoPreview()
        {
            List<PointF> pos; string err;
            if (!ComputePositions(out pos, out err)) { MessageBox.Show(this, err); return; }
            preview = pos;
            map.Preview.Clear();
            foreach (var p in pos) map.Preview.Add(new DrawUnit(SelPlayer, p.X, p.Y));
            map.Invalidate();
            ShowResult(pos.Count);
        }

        void ShowResult(int n)
        {
            int want = (int)nudCount.Value;
            lblResult.ForeColor = n < want ? Color.DarkRed : Color.DarkGreen;
            lblResult.Text = n < want
                ? "Chỉ còn chỗ trống cho " + n + "/" + want + " quân trong vùng này (viền trắng)."
                : "Đặt được đủ " + n + " quân (viền trắng trên bản đồ).";
        }

        void CommitAdd()
        {
            List<PointF> pos; string err;
            if (!ComputePositions(out pos, out err)) { MessageBox.Show(this, err); return; }
            if (pos.Count == 0) { MessageBox.Show(this, "Không còn chỗ trống phù hợp trong vùng đã chọn."); return; }
            if (pos.Count < nudCount.Value &&
                MessageBox.Show(this, "Chỉ đặt được " + pos.Count + "/" + nudCount.Value + " quân. Vẫn thêm?", "Thiếu chỗ", MessageBoxButtons.YesNo) != DialogResult.Yes)
                return;
            var it = (UnitItem)lbUnits.SelectedItem;
            var rnd = new Random();
            var b = new Batch { List = SelPlayer };
            foreach (var p in pos)
            {
                int dir = cbDir.SelectedIndex == 8 ? rnd.Next(8) : cbDir.SelectedIndex;
                b.Added.Add(ScnUnit.Make(p.X, p.Y, it.Id, (float)(dir * Math.PI / 4)));
            }
            b.Label = "+" + pos.Count + " " + UnitName(it.Id) + " → P" + (SelPlayer + 1);
            batches.Add(b);
            RefreshBatches();
            ShowResult(pos.Count);
            stMain.Text = "Đã thêm vào danh sách: " + b.Label + ". Bấm \"Lưu\" để ghi file.";
        }

        void CommitRemove()
        {
            if (scn == null) return;
            if (map.SelBmp.IsEmpty) { MessageBox.Show(this, "Hãy kéo chuột chọn vùng trên bản đồ trước."); return; }
            var it = lbUnits.SelectedItem as UnitItem;
            if (chkRemoveOnlyType.Checked && it == null) { MessageBox.Show(this, "Hãy chọn loại quân ở mục 2 (hoặc bỏ dấu \"Chỉ xóa loại quân đang chọn\")."); return; }
            var already = new HashSet<ScnUnit>();
            foreach (var bb in batches) already.UnionWith(bb.Removed);
            var b = new Batch { List = SelPlayer };
            foreach (var u in scn.Lists[SelPlayer])
            {
                if (already.Contains(u)) continue;
                if (chkRemoveOnlyType.Checked && u.Type != it.Id) continue;
                if (map.InSelection(u.X, u.Y)) b.Removed.Add(u);
            }
            if (b.Removed.Count == 0) { MessageBox.Show(this, "Không có quân phù hợp trong vùng chọn (chỉ xóa được quân có sẵn trong file; quân vừa thêm thì bỏ ở danh sách thay đổi)."); return; }
            string what = chkRemoveOnlyType.Checked ? UnitName(it.Id) : "đơn vị";
            if (MessageBox.Show(this, "Xóa " + b.Removed.Count + " " + what + " của P" + (SelPlayer + 1) + " trong vùng chọn?", "Xác nhận", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            b.Label = "−" + b.Removed.Count + " " + what + " của P" + (SelPlayer + 1);
            batches.Add(b);
            RefreshBatches();
        }

        void SaveScenario()
        {
            if (scn == null || batches.Count == 0) return;

            // units whose type does not exist in the empires.dat on disk would be dropped by the game
            var missing = batches.SelectMany(b => b.Added).Select(u => u.Type).Distinct().Where(t => !savedIds.Contains(t)).ToList();
            if (missing.Count > 0 && dat != null)
            {
                var r = MessageBox.Show(this, "Scenario có quân mới chưa được lưu vào empires.dat: " + string.Join(", ", missing.Select(t => UnitName(t) + " [" + t + "]")) +
                                              "\nNếu không lưu empires.dat, game sẽ KHÔNG có quân này và Editor sẽ xóa chúng.\n\nLưu empires.dat ngay bây giờ?",
                    "Quân mới chưa lưu", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
                if (r == DialogResult.Cancel) return;
                if (r == DialogResult.Yes && !SaveDat(false)) return;
            }
            try
            {
                var lists = CurrentLists();
                uint next = Math.Max(scn.NextId, scn.MaxId() + 1);
                var addedSet = new HashSet<ScnUnit>(batches.SelectMany(b => b.Added));
                for (int l = 0; l < 8; l++)
                    foreach (var u in lists[l])
                        if (addedSet.Contains(u)) u.Id = next++;
                ShowScenario(scn.Save(lists, next));
                stMain.Text = "Đã lưu " + scn.Path + " (" + scn.Lists.Sum(x => x.Count) + " đơn vị).";
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Lỗi khi lưu: " + ex.Message, "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // =====================================================================================
        // Tab 2: empires.dat
        // =====================================================================================

        class Field
        {
            public string Label;
            public NumericUpDown Box;
            public Func<DatUnit, bool> Applies;
            public Func<DatUnit, decimal> Get;
            public Action<DatUnit, decimal> Set;
            public bool Combat;
            public decimal Orig;
        }

        void BuildDatTab(TabPage tp)
        {
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 36, Padding = new Padding(4), WrapContents = false };
            var bOpen = new Button { Text = "Mở empires.dat khác...", Width = 160, Height = 26 };
            var bSave = new Button { Text = "💾 Lưu empires.dat", Width = 150, Height = 26, Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
            lblDatFile = new Label { AutoSize = true, Padding = new Padding(6, 6, 0, 0) };
            bOpen.Click += delegate
            {
                using (var ofd = new OpenFileDialog { Filter = "empires.dat|*.dat" })
                    if (ofd.ShowDialog(this) == DialogResult.OK) LoadDat(ofd.FileName);
            };
            bSave.Click += delegate { SaveDat(); };
            top.Controls.AddRange(new Control[] { bOpen, bSave, lblDatFile });

            // global options (whole empires.dat, not the unit being edited)
            var cfg = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 30, Padding = new Padding(4, 2, 4, 2), WrapContents = false };
            chkKeepCorpses = new CheckBox
            {
                Text = "Giữ xác quân vĩnh viễn (không phân hủy, xác luôn giữ hình lúc vừa chết)",
                AutoSize = true, Font = new Font("Segoe UI", 9f, FontStyle.Bold), Padding = new Padding(0, 3, 0, 0)
            };
            chkKeepCorpses.CheckedChanged += delegate { ToggleKeepCorpses(); };
            cfg.Controls.Add(chkKeepCorpses);
            cfg.Controls.Add(new Label { AutoSize = true, ForeColor = Color.DimGray, Padding = new Padding(8, 7, 0, 0), Text = "Áp dụng cho mọi phe - bật/tắt xong bấm \"Lưu empires.dat\"." });

            var left = new Panel { Dock = DockStyle.Left, Width = 380 };
            tbDatSearch = new TextBox { Dock = DockStyle.Top };
            tbDatSearch.TextChanged += delegate { FillDatList(); };
            lbDat = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
            lbDat.SelectedIndexChanged += delegate
            {
                if (switchingUnit) return;
                var it = lbDat.SelectedItem as UnitItem;
                if (it == null || (it.Id == editingId && editing != null)) return;   // list refresh (search, apply): keep the boxes as they are
                switchingUnit = true;
                try
                {
                    if (!ResolveUnapplied("chuyển sang quân khác")) { SelectInList(editingId); return; }
                    ShowDatUnit(it.Id);
                    SelectInList(it.Id);
                }
                finally { switchingUnit = false; }
            };
            left.Controls.Add(lbDat);
            left.Controls.Add(tbDatSearch);
            left.Controls.Add(new Label { Text = "Tìm quân theo tên / ID:", Dock = DockStyle.Top, Height = 20 });

            var right = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            tp.Controls.Add(right);
            tp.Controls.Add(left);
            tp.Controls.Add(cfg);
            tp.Controls.Add(top);

            var s = new Stack(right, 520);
            lblDatInfo = s.Add(new Label { Font = new Font("Segoe UI", 10f, FontStyle.Bold) }, 44);
            tbDisplay = s.Row("Tên hiển thị trong game:", new TextBox(), 24, 200);
            tbName = s.Row("Tên nội bộ (internal):", new TextBox(), 24, 200);
            s.Add(new Label { ForeColor = Color.DimGray, Text = "Tên hiển thị được ghi vào language.dll khi bấm Lưu (nên viết không dấu, game cũ không hiện đúng tiếng Việt có dấu)." }, 20);
            chkHide = s.Add(new CheckBox { Text = "Ẩn trong Scenario Editor của game" }, 22);

            s.Add(Header("Chỉ số"), 22);
            AddField(s, "Máu (HP)", 0, 32767, 0, u => true, u => u.HP, (u, v) => u.HP = (int)v, false);
            AddField(s, "Tầm nhìn", 0, 100, 2, u => true, u => (decimal)u.LOS, (u, v) => u.LOS = (float)v, false);
            AddField(s, "Tốc độ di chuyển", 0, 50, 2, u => u.HasSpeed, u => (decimal)u.Speed, (u, v) => u.Speed = (float)v, false);
            AddField(s, "Bán kính va chạm X", 0, 10, 2, u => true, u => (decimal)u.SizeX, (u, v) => u.SizeX = (float)v, false);
            AddField(s, "Bán kính va chạm Y", 0, 10, 2, u => true, u => (decimal)u.SizeY, (u, v) => u.SizeY = (float)v, false);
            numAtkMelee = s.Row("Công cận chiến:", Num(0, 32767, 0, 0), 24, 200);
            numAtkPierce = s.Row("Công xuyên (tên, đá...):", Num(0, 32767, 0, 0), 24, 200);
            numArmMelee = s.Row("Giáp cận chiến (giáp trong game):", Num(-32768, 32767, 0, 0), 24, 200);
            numArmPierce = s.Row("Giáp chống tên (giáp xuyên):", Num(-32768, 32767, 0, 0), 24, 200);
            tbAttacks = s.Row("Nâng cao - Công (loại:giá trị):", new TextBox(), 24, 200);
            tbArmours = s.Row("Nâng cao - Giáp (loại:giá trị):", new TextBox(), 24, 200);
            s.Add(new Label
            {
                ForeColor = Color.DimGray,
                Text = "Chỉ cần sửa 4 ô số ở trên, 2 ô \"Nâng cao\" tự cập nhật theo. Trong ô nâng cao: số TRƯỚC dấu ':' là LOẠI (4 = cận chiến, 3 = xuyên/tên) - KHÔNG đổi; số SAU là giá trị.\n" +
                       "Ví dụ giáp \"9:-5, 4:10, 3:0\" = giáp cận chiến 10, giáp tên 0 (dòng 9:-5 có sẵn ở quân gốc, giữ nguyên)."
            }, 46);
            numAtkMelee.ValueChanged += delegate { NumToPairs(tbAttacks, 4, numAtkMelee); };
            numAtkPierce.ValueChanged += delegate { NumToPairs(tbAttacks, 3, numAtkPierce); };
            numArmMelee.ValueChanged += delegate { NumToPairs(tbArmours, 4, numArmMelee); };
            numArmPierce.ValueChanged += delegate { NumToPairs(tbArmours, 3, numArmPierce); };
            tbAttacks.TextChanged += delegate { PairsToNums(); };
            tbArmours.TextChanged += delegate { PairsToNums(); };
            AddField(s, "Tầm bắn", 0, 100, 2, u => u.Has50, u => (decimal)u.MaxRange, (u, v) => u.MaxRange = (float)v, true);
            AddField(s, "Tầm bắn tối thiểu", 0, 100, 2, u => u.Has50, u => (decimal)u.MinRange, (u, v) => u.MinRange = (float)v, true);
            AddField(s, "Thời gian hồi đòn (giây)", 0, 100, 2, u => u.Has50, u => (decimal)u.Reload, (u, v) => u.Reload = (float)v, true);
            AddField(s, "Độ chính xác (%)", 0, 100, 0, u => u.Has50, u => u.Accuracy, (u, v) => u.Accuracy = (int)v, true);

            s.Add(Header("Huấn luyện"), 22);
            AddField(s, "Thời gian huấn luyện (giây)", 0, 32767, 0, u => u.Creatable, u => u.TrainTime, (u, v) => u.TrainTime = (int)v, false);
            AddField(s, "Giá - Thức ăn", 0, 32767, 0, u => u.Creatable, u => u.Cost(0), null, false);
            AddField(s, "Giá - Gỗ", 0, 32767, 0, u => u.Creatable, u => u.Cost(1), null, false);
            AddField(s, "Giá - Vàng", 0, 32767, 0, u => u.Creatable, u => u.Cost(3), null, false);
            AddField(s, "Giá - Đá", 0, 32767, 0, u => u.Creatable, u => u.Cost(2), null, false);

            s.Add(Header("Model (hình ảnh)"), 22);
            AddField(s, "Hình đứng (graphic ID)", -1, 32767, 0, u => true, u => u.StandingGfx, (u, v) => u.StandingGfx = (int)v, false);
            AddField(s, "Hình chết", -1, 32767, 0, u => true, u => u.DyingGfx, (u, v) => u.DyingGfx = (int)v, false);
            AddField(s, "Hình xác", -1, 32767, 0, u => true, u => u.UndeadGfx, (u, v) => u.UndeadGfx = (int)v, false);
            AddField(s, "Hình di chuyển", -1, 32767, 0, u => u.HasWalk, u => u.WalkGfx, (u, v) => u.WalkGfx = (int)v, false);
            AddField(s, "Hình di chuyển 2", -1, 32767, 0, u => u.HasWalk, u => u.RunGfx, (u, v) => u.RunGfx = (int)v, false);
            AddField(s, "Hình tấn công", -1, 32767, 0, u => u.Has50, u => u.AttackGfx, (u, v) => u.AttackGfx = (int)v, false);
            cbModelFrom = s.Row("Lấy model từ quân:", new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }, 24, 200);
            var bModel = s.Add(new Button { Text = "Chép model của quân trên vào các ô hình ảnh" }, 26);
            bModel.Click += delegate { CopyModel(); };

            s.Y += 8;
            var bApply = s.Add(new Button { Text = "✔ Áp dụng thay đổi cho quân này (mọi phe)", Font = new Font("Segoe UI", 9f, FontStyle.Bold) }, 30);
            bApply.Click += delegate { ApplyDat(); };
            var bClone = s.Add(new Button { Text = "✚ Tạo quân MỚI từ quân này (sao chép chỉ số + model)..." }, 30);
            bClone.Click += delegate { CloneDat(); };
            s.Add(new Label
            {
                ForeColor = Color.DarkRed,
                Text = "Lưu ý: sửa empires.dat ảnh hưởng MỌI ván chơi bằng Empiresx.exe. Chơi mạng thì mọi máy phải dùng cùng file.\n" +
                       "Khi lưu, file được ghi đè trực tiếp (không sao lưu). Thoát game trước khi lưu.\n" +
                       "Tên hiển thị của quân mới được ghi vào language.dll khi lưu (cần đóng game và mọi cửa sổ AoeUnitTool khác).\n" +
                       "Quân mới không nhận nâng cấp (công nghệ) của quân gốc. Scenario có quân mới chỉ chạy với empires.dat đã sửa."
            }, 80);
        }

        // =====================================================================================
        // Tab 3: computer-player aggressiveness (data2\*.per)
        // =====================================================================================

        void BuildAiTab(TabPage tp)
        {
            var s = new Stack(tp, 700);
            s.Add(Header("Mức độ hiếu chiến của máy dùng tính cách trong data2"), 22);
            var cb = s.Row("Cấp độ:", new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }, 24, 80);
            cb.Items.AddRange(AiPersonality.Levels);
            var lbl = s.Add(new Label { ForeColor = Color.DarkBlue }, 22);
            Action show = delegate
            {
                int cur = AiPersonality.Current(gameDir);
                lbl.Text = "Đang dùng: " + (cur < 0 ? "không đồng nhất (bấm Áp dụng để đặt lại)" : AiPersonality.Levels[cur]) + "   (" + AiPersonality.Files(gameDir).Length + " file .per trong data2)";
                cb.SelectedIndex = Math.Max(0, cur);
            };
            var bApply = s.Add(new Button { Text = "✔ Áp dụng cấp độ này", Font = new Font("Segoe UI", 9f, FontStyle.Bold) }, 30);
            bApply.Click += delegate
            {
                try
                {
                    int n = AiPersonality.Apply(gameDir, cb.SelectedIndex);
                    show();
                    stMain.Text = "Đã ghi " + n + " file tính cách máy: " + AiPersonality.Levels[cb.SelectedIndex] + ". Có hiệu lực từ ván chơi mới.";
                }
                catch (Exception ex) { MessageBox.Show(this, "Lỗi: " + ex.Message, "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            };
            var player = s.Row("Phe trong scenario:", new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }, 24, 145);
            player.Items.AddRange(PlayerNames);
            player.SelectedIndex = 1;
            var copy = s.Add(new Button { Text = "Chọn scenario và tạo bản sao với AI của phe này…" }, 30);
            cb.SelectedIndexChanged += delegate { copy.Enabled = cb.SelectedIndex > 0; };
            copy.Click += delegate
            {
                try
                {
                    using (var open = new OpenFileDialog { Filter = "Scenario|*.scx;*.scn", InitialDirectory = Path.Combine(gameDir, "scenario") })
                    {
                        if (open.ShowDialog(this) != DialogResult.OK) return;
                        string ext = Path.GetExtension(open.FileName);
                        using (var save = new SaveFileDialog { Filter = "Scenario|*" + ext, InitialDirectory = Path.GetDirectoryName(open.FileName),
                            FileName = Path.GetFileNameWithoutExtension(open.FileName) + "_AI" + cb.SelectedIndex + "_P" + (player.SelectedIndex + 1) + ext })
                        {
                            if (save.ShowDialog(this) != DialogResult.OK) return;
                            if (File.Exists(save.FileName)) throw new IOException("Hãy chọn tên mới để tạo bản sao scenario.");
                            ScenarioPersonality.SaveCopy(open.FileName, save.FileName, player.SelectedIndex, cb.SelectedIndex);
                            stMain.Text = "Đã tạo " + save.FileName + " với AI mới cho " + player.Text + ".";
                        }
                    }
                }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "Tạo bản sao scenario"); }
            };
            s.Add(new Label
            {
                ForeColor = Color.DimGray,
                Text = "Sửa các file data2\\*.per (tính cách máy). Bản gốc được giữ ở data2\\per_goc\\ - chọn cấp 0 để khôi phục.\n\n" +
                       "Cấp 1: 6 nhóm tấn công × tối đa 20 quân, ít rút lui.\n" +
                       "Cấp 2: 12 nhóm × 50 quân, không giữ quân phòng thủ, tấn công liên tục (5 giây/đợt).\n" +
                       "Cấp 3: 25 nhóm × 100 quân, không rút lui, không nghỉ giữa các đợt, quân rảnh bị điều đi đánh ngay, phản ứng với địch trong 200 ô.\n" +
                       "Cấp 4: dành 1 nhóm 1–2 quân đi thăm dò trên bộ; lập tối đa 3 nhóm tấn công, mỗi nhóm 4–12 quân. Giữ 1 nhóm nhỏ phòng thủ. Máy cần đủ quân và đường tới địch.\n\n" +
                       "Lưu ý:\n" +
                       "- Có hiệu lực khi bắt đầu ván MỚI (thoát ra vào lại scenario).\n" +
                       "- Scenario có thể dùng tính cách nhúng riêng; sửa data2 không cập nhật bản nhúng.\n" +
                       "- AI của AoE không có lệnh \"ưu tiên phá Wonder\": máy tự chọn mục tiêu. Cấp cao làm máy đánh liên tục\n" +
                       "  với gần hết quân nên Wonder sẽ bị tấn công nhiều hơn, nhưng không bảo đảm máy nhắm thẳng vào Wonder.\n" +
                       "- Cấp cao + rất nhiều quân = máy phải tính nhiều hơn, game có thể chậm hơn."
            }, 220);
            show();
        }

        // =====================================================================================
        // Tab 4: selection limit (patches Empiresx.exe)
        // =====================================================================================

        void BuildSelectTab(TabPage tp)
        {
            var s = new Stack(tp, 700);
            s.Add(Header("Số quân tối đa được chọn cùng lúc (kéo chuột / Shift+click / nhóm Ctrl+số)"), 22);
            var lbl = s.Add(new Label { ForeColor = Color.DarkBlue, UseMnemonic = false }, 22);
            var rb20 = s.Add(new RadioButton { Text = "20 quân" }, 22);
            var rb40 = s.Add(new RadioButton { Text = "40 quân" }, 22);
            var rb60 = s.Add(new RadioButton { Text = "60 quân" }, 22);
            var rbMax = s.Add(new RadioButton { Text = "Tối đa: " + SelectionPatch.Max + " quân" }, 22);
            var rbOther = s.Add(new RadioButton { Text = "Số khác:" }, 22);
            var nud = Num(1, SelectionPatch.Max, 0, 80);
            nud.Left = 110; nud.Top = rbOther.Top; nud.Width = 80;
            rbOther.Width = 100;
            tp.Controls.Add(nud);
            nud.ValueChanged += delegate { rbOther.Checked = true; };
            var buttons = new[] { rb20, rb40, rb60, rbMax };
            var values = new[] { 20, 40, 60, SelectionPatch.Max };

            Action show = delegate
            {
                int cur = SelectionPatch.Current(gameDir);
                lbl.Text = cur == -2 ? "Không thấy Empiresx.exe trong " + gameDir
                         : cur == -1 ? "Empiresx.exe là phiên bản lạ (hoặc đã bị chương trình khác sửa) - không vá được."
                         : cur == SelectionPatch.Original ? "Đang dùng: " + cur + " quân (gốc của game)"
                         : "Đang dùng: " + cur + " quân (đã vá)";
                int i = Array.IndexOf(values, cur);
                if (i >= 0) buttons[i].Checked = true;
                else if (cur > 0) { nud.Value = cur; rbOther.Checked = true; }
            };

            var bApply = s.Add(new Button { Text = "✔ Áp dụng (sửa Empiresx.exe)", Font = new Font("Segoe UI", 9f, FontStyle.Bold) }, 30);
            bApply.Click += delegate
            {
                int n = rbOther.Checked ? (int)nud.Value : -1;
                for (int i = 0; i < buttons.Length; i++) if (buttons[i].Checked) n = values[i];
                if (n < 1) { MessageBox.Show(this, "Hãy chọn số quân.", "Chọn số quân"); return; }
                try
                {
                    SelectionPatch.Apply(gameDir, n);
                    show();
                    stMain.Text = "Đã đặt số quân chọn cùng lúc = " + n + ". Mở lại game để có hiệu lực.";
                }
                catch (Exception ex) { MessageBox.Show(this, "Lỗi: " + ex.Message, "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            };
            var bRestore = s.Add(new Button { Text = "↺ Khôi phục Empiresx.exe gốc (25 quân)" }, 28);
            bRestore.Click += delegate
            {
                try
                {
                    if (SelectionPatch.Restore(gameDir)) { show(); stMain.Text = "Đã khôi phục Empiresx.exe gốc từ Empiresx.exe.goc."; }
                    else MessageBox.Show(this, "Chưa có bản sao lưu Empiresx.exe.goc (chưa vá lần nào).", "Khôi phục");
                }
                catch (Exception ex) { MessageBox.Show(this, "Lỗi: " + ex.Message, "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            };
            s.Add(new Label
            {
                ForeColor = Color.DimGray,
                Text = "Sửa trực tiếp Empiresx.exe (Rise of Rome). Lần vá đầu tiên, bản gốc được sao lưu thành Empiresx.exe.goc.\n\n" +
                       "Tối đa " + SelectionPatch.Max + " quân: đây là giới hạn của cách vá (các phép so sánh trong game dùng số 1 byte có dấu).\n" +
                       "Một lần kéo chuột gom được tới 256 quân trong khung, nên chọn " + SelectionPatch.Max + " quân bằng 1 lần kéo là được.\n\n" +
                       "Lưu ý:\n" +
                       "- THOÁT GAME trước khi bấm Áp dụng. Có hiệu lực khi mở lại game.\n" +
                       "- Chỉ sửa Empiresx.exe (Rise of Rome). Empires.exe (bản gốc không có Rise of Rome) không bị đụng tới.\n" +
                       "- Chơi mạng: mọi máy nên dùng cùng 1 file Empiresx.exe đã vá (chưa kiểm chứng chơi mạng với nhiều quân).\n" +
                       "- Khôi phục: bấm nút Khôi phục, hoặc tự đổi tên Empiresx.exe.goc thành Empiresx.exe."
            }, 200);
            show();
        }

        void AddField(Stack s, string label, decimal min, decimal max, int dec, Func<DatUnit, bool> applies, Func<DatUnit, decimal> get, Action<DatUnit, decimal> set, bool combat)
        {
            var box = s.Row(label + ":", Num(min, max, dec, 0), 24, 200);
            fields.Add(new Field { Label = label, Box = box, Applies = applies, Get = get, Set = set, Combat = combat });
        }

        void LoadDat(string path)
        {
            try
            {
                Cursor = Cursors.WaitCursor;
                dat = DatFile.Load(path);
                editing = null;              // the list re-selects editingId and shows it from the new data
                infoCache.Clear();
                Lang.Pending.Clear();
                savedIds = new HashSet<int>(dat.AllIds());
                SetDirty(false);
                ShowKeepCorpses();
                FillDatList();
                FillUnitList();
                stMain.Text = "Đã đọc " + path;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Không đọc được empires.dat:\n" + ex.Message, "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally { Cursor = Cursors.Default; }
        }

        /// <summary>Shows the "keep corpses" state of the loaded data without triggering a change.</summary>
        void ShowKeepCorpses()
        {
            syncingCorpses = true;
            chkKeepCorpses.Checked = dat != null && dat.CorpsesKept();
            syncingCorpses = false;
        }

        void ToggleKeepCorpses()
        {
            if (syncingCorpses) return;
            if (dat == null) { ShowKeepCorpses(); return; }
            bool keep = chkKeepCorpses.Checked;
            int n = dat.SetKeepCorpses(keep);
            if (n == 0)
            {
                ShowKeepCorpses();
                MessageBox.Show(this, "Không tìm thấy xác quân nào trong empires.dat này.", "Giữ xác quân");
                return;
            }
            infoCache.Clear();
            SetDirty(true);
            ShowKeepCorpses();
            stMain.Text = (keep ? "Đã BẬT giữ xác quân vĩnh viễn" : "Đã TẮT giữ xác quân (xác phân hủy như gốc)") + " cho " + n +
                          " loại xác - CHƯA LƯU: bấm \"Lưu empires.dat\" thì game mới thấy.";
        }

        void SetDirty(bool dirty)
        {
            datDirty = dirty;
            if (dat == null) return;
            lblDatFile.Text = dat.Path + "   (" + dat.Version + ", " + dat.Civs.Count + " phe)" + (dirty ? "   ● CÓ THAY ĐỔI CHƯA LƯU" : "");
            lblDatFile.ForeColor = dirty ? Color.Red : SystemColors.ControlText;
            if (tpDatPage != null) tpDatPage.Text = "2. Chỉ số quân / Tạo quân mới (empires.dat)" + (dirty ? " *" : "");
        }

        static string ToAsciiName(string s)
        {
            var sb = new System.Text.StringBuilder();
            foreach (char c in s.Normalize(System.Text.NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                char x = c == 'đ' ? 'd' : c == 'Đ' ? 'D' : c;
                sb.Append(x < 32 || x > 126 ? '_' : x);
            }
            string r = sb.ToString().Trim();
            return r.Length > 30 ? r.Substring(0, 30) : r;
        }

        /// <summary>Gives unit <paramref name="id"/> its own in-game name (custom string id in language.dll).</summary>
        void SetDisplayName(int id, string text)
        {
            var u = dat.Get(id);
            int lid = u.LangName;
            if (!Lang.IsCustom(lid))
            {
                lid = Lang.AllocateCustomId();
                if (lid < 0) throw new Exception("Hết chỗ cho tên tùy chỉnh trong language.dll.");
                int l2 = lid;
                dat.ForAll(id, x => x.LangName = l2);
            }
            Lang.Pending[lid] = text;
        }

        void FillDatList()
        {
            if (dat == null) return;
            string q = tbDatSearch.Text.Trim().ToLowerInvariant();
            var items = new List<UnitItem>();
            foreach (int id in dat.AllIds())
            {
                var u = dat.Get(id);
                if (u == null) continue;
                string kind = u.Type == 70 ? "quân" : u.Type == 80 ? "nhà" : u.Type == 60 ? "đạn" : "loại " + u.Type;
                string disp = u.DisplayName;
                string text = disp + "   [" + id + "]  " + (disp != u.Name ? u.Name + "  " : "") + "(" + kind + ")";
                items.Add(new UnitItem { Id = id, Text = text });
            }
            lbDat.BeginUpdate();
            lbDat.Items.Clear();
            foreach (var it in items) if (q.Length == 0 || it.Text.ToLowerInvariant().Contains(q)) lbDat.Items.Add(it);
            lbDat.EndUpdate();
            cbModelFrom.BeginUpdate();
            cbModelFrom.Items.Clear();
            foreach (var it in items) cbModelFrom.Items.Add(it);
            cbModelFrom.EndUpdate();
            if (editingId >= 0)
                foreach (UnitItem it in lbDat.Items) if (it.Id == editingId) { lbDat.SelectedItem = it; break; }
        }

        static string PairsToText(List<int[]> l) { return string.Join(", ", l.Select(a => a[0] + ":" + a[1])); }

        bool syncingCombat, switchingUnit;

        void SelectInList(int id)
        {
            foreach (UnitItem x in lbDat.Items) if (x.Id == id) { lbDat.SelectedItem = x; return; }
        }

        /// <summary>Number box -> the matching class in the advanced text. An existing class is updated; a missing one is added only when non-zero.</summary>
        void NumToPairs(TextBox tb, int cls, NumericUpDown n)
        {
            if (syncingCombat) return;
            List<int[]> l;
            if (!TryParsePairs(tb.Text, out l)) return;
            int v = (int)n.Value;
            var p = l.FirstOrDefault(a => a[0] == cls);
            if (p != null) p[1] = v;
            else if (v != 0) l.Add(new[] { cls, v });
            else return;
            syncingCombat = true;
            tb.Text = PairsToText(l);
            syncingCombat = false;
        }

        /// <summary>Advanced text -> number boxes.</summary>
        void PairsToNums()
        {
            if (syncingCombat) return;
            syncingCombat = true;
            List<int[]> l;
            if (TryParsePairs(tbAttacks.Text, out l)) { SetNum(numAtkMelee, l, 4); SetNum(numAtkPierce, l, 3); }
            if (TryParsePairs(tbArmours.Text, out l)) { SetNum(numArmMelee, l, 4); SetNum(numArmPierce, l, 3); }
            syncingCombat = false;
        }

        static void SetNum(NumericUpDown n, List<int[]> l, int cls)
        {
            var p = l.FirstOrDefault(a => a[0] == cls);
            n.Value = Math.Max(n.Minimum, Math.Min(n.Maximum, p == null ? 0 : p[1]));
        }

        static bool TryParsePairs(string t, out List<int[]> res)
        {
            res = new List<int[]>();
            foreach (var part in t.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = part.Split(':');
                int a, b;
                if (kv.Length != 2 || !int.TryParse(kv[0].Trim(), out a) || !int.TryParse(kv[1].Trim(), out b)) return false;
                if (a < -32768 || a > 32767 || b < -32768 || b > 32767) return false;
                res.Add(new[] { a, b });
            }
            return true;
        }

        void ShowDatUnit(int id)
        {
            editing = dat.Get(id);
            editingId = id;
            if (editing == null) return;
            var u = editing;
            lblDatInfo.Text = u.DisplayName + "  [ID " + id + "]  -  " + u.Name + "\nLoại dữ liệu " + u.Type + ", class " + u.Class;
            tbName.Text = u.Name;
            tbDisplay.Text = u.DisplayName;
            chkHide.Checked = u.HideInEditor;
            foreach (var f in fields)
            {
                bool ok = f.Applies(u);
                f.Box.Enabled = ok;
                f.Orig = ok ? Math.Round(f.Get(u), f.Box.DecimalPlaces) : 0;
                f.Box.Value = Math.Max(f.Box.Minimum, Math.Min(f.Box.Maximum, f.Orig));
            }
            tbAttacks.Enabled = tbArmours.Enabled = u.Has50;
            numAtkMelee.Enabled = numAtkPierce.Enabled = numArmMelee.Enabled = numArmPierce.Enabled = u.Has50;
            tbAttacks.Text = u.Has50 ? PairsToText(u.Attacks) : "";
            tbArmours.Text = u.Has50 ? PairsToText(u.Armours) : "";
            PairsToNums();
        }

        void CopyModel()
        {
            var it = cbModelFrom.SelectedItem as UnitItem;
            if (it == null || editing == null) return;
            var m = dat.Get(it.Id);
            foreach (var f in fields)
            {
                if (!f.Box.Enabled) continue;
                if (f.Label.StartsWith("Hình") && f.Applies(m))
                    f.Box.Value = Math.Max(f.Box.Minimum, Math.Min(f.Box.Maximum, f.Get(m)));
            }
            stMain.Text = "Đã chép model của " + m.DisplayName + " - bấm \"Áp dụng\" để ghi vào quân đang sửa.";
        }

        /// <summary>Commits text being typed in the number boxes (NumericUpDown only takes it on Enter / leaving the box).</summary>
        void CommitBoxes()
        {
            foreach (var f in fields) { var v = f.Box.Value; }
            foreach (var n in new[] { numAtkMelee, numAtkPierce, numArmMelee, numArmPierce }) { var v = n.Value; }   // fires ValueChanged -> advanced text
        }

        /// <summary>True when the boxes on tab 2 differ from the unit's data, i.e. the user edited but did not press "Áp dụng".</summary>
        bool HasUnappliedEdits()
        {
            if (editing == null || dat == null) return false;
            CommitBoxes();
            var u = editing;
            if (fields.Any(Edited)) return true;
            if (u.Has50)
            {
                List<int[]> l;
                if (!TryParsePairs(tbAttacks.Text, out l) || PairsToText(l) != PairsToText(u.Attacks)) return true;
                if (!TryParsePairs(tbArmours.Text, out l) || PairsToText(l) != PairsToText(u.Armours)) return true;
            }
            return tbName.Text.Trim() != u.Name.Trim() || tbDisplay.Text.Trim() != u.DisplayName.Trim() || chkHide.Checked != u.HideInEditor;
        }

        /// <summary>The box differs from what ShowDatUnit put in it (values outside the box range are shown clamped).</summary>
        static bool Edited(Field f)
        {
            return f.Box.Enabled && f.Box.Value != Math.Max(f.Box.Minimum, Math.Min(f.Box.Maximum, f.Orig));
        }

        /// <summary>
        /// Before leaving the current unit (save / pick another unit): if there are edits not yet applied, ask.
        /// Returns false when the user cancels or applying fails.
        /// </summary>
        bool ResolveUnapplied(string action)
        {
            if (!HasUnappliedEdits()) return true;
            var r = MessageBox.Show(this, "Bạn đã sửa chỉ số của \"" + editing.DisplayName + "\" [ID " + editingId + "] nhưng CHƯA bấm \"Áp dụng\".\n\n" +
                                          "Áp dụng các thay đổi đó rồi " + action + "?\n(Yes = áp dụng, No = bỏ các thay đổi đó, Cancel = quay lại)",
                                    "Chưa áp dụng", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
            if (r == DialogResult.Cancel) return false;
            if (r == DialogResult.Yes) return ApplyDat();
            ShowDatUnit(editingId);   // discard
            return true;
        }

        bool ApplyDat()
        {
            if (editing == null) return false;
            CommitBoxes();
            var u = editing;
            int id = editingId;
            List<int[]> atk = null, arm = null;
            if (u.Has50)
            {
                if (!TryParsePairs(tbAttacks.Text, out atk)) { MessageBox.Show(this, "Ô Công sai định dạng. Ví dụ: 4:9, 3:2"); return false; }
                if (!TryParsePairs(tbArmours.Text, out arm)) { MessageBox.Show(this, "Ô Giáp sai định dạng. Ví dụ: 4:1, 3:0"); return false; }
                // Changing the class numbers (left of ':') is almost always a mistake: a unit without armour class 4/3
                // takes (almost) no damage of that kind.
                var oldCls = string.Join(",", u.Armours.Select(a => a[0]).OrderBy(c => c));
                var newCls = string.Join(",", arm.Select(a => a[0]).OrderBy(c => c));
                if (oldCls != newCls && MessageBox.Show(this,
                        "Bạn đã đổi LOẠI giáp (số trước dấu ':'): " + oldCls + " → " + newCls + ".\n" +
                        "Số trước ':' là loại (4 = cận chiến, 3 = tên), số sau mới là giá trị. Thiếu loại 4/3 thì quân gần như không mất máu với đòn loại đó.\n\n" +
                        "Muốn chỉnh giáp thì dùng ô \"Giáp cận chiến\" / \"Giáp chống tên\". Vẫn áp dụng loại giáp mới?",
                        "Kiểm tra lại giáp", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return false;
            }
            string newName = tbName.Text.Trim();
            if (newName.Length == 0 || newName.Length > 30 || newName.Any(c => c > 255)) { MessageBox.Show(this, "Tên nội bộ phải có 1-30 ký tự, không dấu."); return false; }
            string newDisplay = tbDisplay.Text.Trim();
            if (newDisplay.Length == 0 || newDisplay.Length > 60) { MessageBox.Show(this, "Tên hiển thị phải có 1-60 ký tự."); return false; }

            var costFields = fields.Where(f => f.Label.StartsWith("Giá")).ToList();
            bool costChanged = costFields.Any(Edited);
            if (costChanged)
            {
                var test = u.Clone();
                if (!test.SetCosts((int)Val("Giá - Thức ăn"), (int)Val("Giá - Gỗ"), (int)Val("Giá - Vàng"), (int)Val("Giá - Đá")))
                {
                    MessageBox.Show(this, "Mỗi quân chỉ có tối đa 3 ô giá (tính cả ô dân số). Hãy để 0 ở bớt loại tài nguyên.");
                    return false;
                }
            }

            int changed = 0;
            bool combatChanged = false;
            foreach (var f in fields)
            {
                if (f.Set == null || !Edited(f)) continue;
                var ff = f;
                decimal v = f.Box.Value;
                dat.ForAll(id, x => ff.Set(x, v));
                changed++;
                if (f.Combat) combatChanged = true;
            }
            if (costChanged)
            {
                int fo = (int)Val("Giá - Thức ăn"), wo = (int)Val("Giá - Gỗ"), go = (int)Val("Giá - Vàng"), st = (int)Val("Giá - Đá");
                dat.ForAll(id, x => x.SetCosts(fo, wo, go, st));
                changed++;
            }
            if (u.Has50 && PairsToText(atk) != PairsToText(u.Attacks)) { dat.ForAll(id, x => x.Attacks = atk.Select(a => (int[])a.Clone()).ToList()); changed++; combatChanged = true; }
            if (u.Has50 && PairsToText(arm) != PairsToText(u.Armours)) { dat.ForAll(id, x => x.Armours = arm.Select(a => (int[])a.Clone()).ToList()); changed++; combatChanged = true; }
            if (combatChanged) dat.ForAll(id, x => x.SyncDisplayed());
            if (newName != u.Name.Trim()) { dat.ForAll(id, x => x.Name = newName); changed++; }
            if (chkHide.Checked != u.HideInEditor) { bool h = chkHide.Checked; dat.ForAll(id, x => x.HideInEditor = h); changed++; }
            if (newDisplay != u.DisplayName.Trim()) { SetDisplayName(id, newDisplay); changed++; }

            infoCache.Clear();
            if (changed > 0) SetDirty(true);
            ShowDatUnit(id);
            FillDatList();
            FillUnitList();
            stMain.Text = changed == 0 ? "Không có gì thay đổi." : "Đã áp dụng " + changed + " thay đổi cho ID " + id + " - CHƯA LƯU: bấm \"Lưu empires.dat\" thì game mới thấy.";
            return true;
        }

        decimal Val(string label) { return fields.First(f => f.Label == label).Box.Value; }

        void CloneDat()
        {
            if (editing == null) return;
            if (!ResolveUnapplied("tạo quân mới")) return;
            string display = Prompt("Tạo quân mới", "Tên quân mới - sẽ hiện trong game (nên viết không dấu, tối đa 60 ký tự).\nQuân mới sao chép toàn bộ chỉ số + model của: " + editing.DisplayName,
                editing.DisplayName + " 2");
            if (display == null) return;
            display = display.Trim();
            string name = ToAsciiName(display);
            if (display.Length == 0 || display.Length > 60 || name.Length == 0) { MessageBox.Show(this, "Tên không hợp lệ."); return; }
            int newId = dat.Clone(editingId, name);
            SetDisplayName(newId, display);
            infoCache.Clear();
            editingId = newId;
            SetDirty(true);
            FillDatList();
            FillUnitList();
            ShowDatUnit(newId);
            MessageBox.Show(this, "Đã tạo quân mới ID " + newId + " (\"" + display + "\") - mới chỉ nằm trong công cụ.\n\n" +
                                  "Bước tiếp:\n1. Sửa chỉ số (HP...) rồi bấm \"Áp dụng\".\n2. Bấm \"Lưu empires.dat\" - BẮT BUỘC, nếu không game sẽ không có quân này\n   và Editor của game sẽ xóa quân này khỏi scenario.\n" +
                                  "3. Ở tab 1 tìm \"" + display + "\" hoặc ID " + newId + " để đặt vào scenario.", "Đã tạo");
        }

        /// <summary>Writes empires.dat (+ pending names into language.dll). Returns true when everything was saved.</summary>
        bool SaveDat(bool ask = true)
        {
            if (dat == null) return false;
            if (!ResolveUnapplied("lưu")) return false;
            if (!datDirty && Lang.Pending.Count == 0)
            {
                MessageBox.Show(this, "Không có thay đổi nào để lưu - empires.dat trên đĩa đã giống dữ liệu trong công cụ.\n\n" +
                                      "Nhớ: sửa ô xong phải bấm \"✔ Áp dụng\" trước, rồi mới \"Lưu empires.dat\".", "Lưu empires.dat");
                return true;
            }
            if (Process.GetProcessesByName("Empiresx").Length > 0 || Process.GetProcessesByName("Empires").Length > 0)
            {
                if (MessageBox.Show(this, "Game đang chạy. Hãy thoát game trước khi lưu (game đang mở có thể khóa file hoặc ghi đè lại). Vẫn lưu?", "Cảnh báo",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return false;
            }
            bool langWritten = false;
            if (Lang.Pending.Count > 0)
            {
                // Another process that loaded language.dll (game, another copy of this tool) makes EndUpdateResource fail with
                // "access denied" - check BEFORE writing empires.dat so the two files never get out of step.
                int self = Process.GetCurrentProcess().Id;
                var others = Process.GetProcesses().Where(p => p.Id != self &&
                        (p.ProcessName.StartsWith("AoeUnitTool", StringComparison.OrdinalIgnoreCase) || p.ProcessName.StartsWith("Empires", StringComparison.OrdinalIgnoreCase)))
                    .Select(p => p.ProcessName + " (pid " + p.Id + ")").ToList();
                if (others.Count > 0 || !Lang.CanWriteMain())
                {
                    MessageBox.Show(this, "Cần ghi tên quân mới vào language.dll nhưng file đang bị chương trình khác mở:\n" +
                                          (others.Count > 0 ? string.Join("\n", others) : "(không rõ)") +
                                          "\n\nHãy đóng chương trình đó (cửa sổ AoeUnitTool cũ: đóng KHÔNG lưu) rồi bấm Lưu lại. Chưa có gì được ghi.",
                                    "Không lưu được", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }
            }
            try
            {
                byte[] data = dat.Serialize();
                DatFile.Parse(data);                     // verify the new data parses before writing
                dat.Save(dat.Path);
                var check = DatFile.Load(dat.Path);      // verify the written file reads back
                savedIds = new HashSet<int>(check.AllIds());
                SetDirty(false);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Lỗi khi lưu empires.dat: " + ex.Message,"Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            try
            {
                langWritten = Lang.WritePending();
            }
            catch (Exception ex)
            {
                SetDirty(true);
                MessageBox.Show(this, "empires.dat đã lưu, nhưng ghi tên quân vào language.dll bị lỗi:\n" + ex.Message +
                                      "\n(Quân vẫn dùng được, chỉ là tên trong game có thể trống.) Thử bấm Lưu lại sau khi thoát game.", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            infoCache.Clear();
            FillDatList();
            FillUnitList();
            stMain.Text = "Đã lưu " + dat.Path + (langWritten ? " + language.dll" : "") + ".";
            return true;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!ResolveUnapplied("thoát")) { e.Cancel = true; return; }
            if (datDirty)
            {
                var r = MessageBox.Show(this, "empires.dat có thay đổi CHƯA LƯU (quân mới / chỉ số). Nếu thoát bây giờ, game sẽ không có các thay đổi này.\n\nLưu empires.dat trước khi thoát?",
                    "Chưa lưu", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
                if (r == DialogResult.Cancel || (r == DialogResult.Yes && !SaveDat(false))) { e.Cancel = true; return; }
            }
            base.OnFormClosing(e);
        }

        string Prompt(string title, string text, string def)
        {
            using (var f = new Form { Text = title, Width = 480, Height = 210, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false })
            {
                var l = new Label { Text = text, Left = 12, Top = 12, Width = 440, Height = 60 };
                var t = new TextBox { Text = def, Left = 12, Top = 78, Width = 440 };
                var ok = new Button { Text = "OK", Left = 280, Top = 120, Width = 80, DialogResult = DialogResult.OK };
                var cancel = new Button { Text = "Hủy", Left = 372, Top = 120, Width = 80, DialogResult = DialogResult.Cancel };
                f.Controls.AddRange(new Control[] { l, t, ok, cancel });
                f.AcceptButton = ok; f.CancelButton = cancel;
                return f.ShowDialog(this) == DialogResult.OK ? t.Text : null;
            }
        }
    }
}
