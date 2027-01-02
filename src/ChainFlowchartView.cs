using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace AtsHelper
{
    public class ChainFlowNode
    {
        public string Key { get; set; }
        public int Column { get; set; } // 0..4
        public string NodeKind { get; set; } // Good, Building, Slot, Race, Event, Order, MapNode
        public string RefId { get; set; }
        public string Title { get; set; }
        public string Subtitle { get; set; }
        public string BadgeText { get; set; }
        public string StatusColor { get; set; } // Hex
        public bool IsCenter { get; set; }
        public bool IsBroken { get; set; }
        public bool IsDimmed { get; set; }
        public bool Clickable { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }

        public ChainFlowNode()
        {
            Width = 192;
            Height = 56;
            StatusColor = "#4A5875";
        }
    }

    public class ChainFlowEdge
    {
        public string FromKey { get; set; }
        public string ToKey { get; set; }
        public string ColorHex { get; set; }
        public bool Dashed { get; set; }
    }

    public class ChainFlowGraphData
    {
        public List<ChainFlowNode> Nodes { get; set; }
        public List<ChainFlowEdge> Edges { get; set; }
        public double CanvasWidth { get; set; }
        public double CanvasHeight { get; set; }

        public ChainFlowGraphData()
        {
            Nodes = new List<ChainFlowNode>();
            Edges = new List<ChainFlowEdge>();
            CanvasWidth = 1320;
            CanvasHeight = 560;
        }
    }

    public class ChainFlowchartView : Border
    {
        private static readonly Brush BgCanvas = MakeBrush("#10141C");
        private static readonly Brush BgBar = MakeBrush("#18202E");
        private static readonly Brush BgNode = MakeBrush("#1D2638");
        private static readonly Brush BgCenter = MakeBrush("#2B2618");
        private static readonly Brush BorderSubtle = MakeBrush("#2E3A52");
        private static readonly Brush AccentGold = MakeBrush("#E0B354");
        private static readonly Brush TextPrimary = MakeBrush("#EAEFF7");
        private static readonly Brush TextMuted = MakeBrush("#93A1B8");

        private readonly GameDatabase _db;
        private readonly DecisionEngine _engine;
        private GameStateContext _ctx;
        private string _focusType = "Good";
        private string _focusId = "[Crafting] Flour";
        private bool _compactBranches = true;
        private double _zoom = 1.0;

        private readonly List<string> _history = new List<string>(); // "Type|Id"
        private Action _onReturnToMini;

        private Button _backMiniBtn;
        private TextBox _searchBox;
        private ListBox _searchResults;
        private WrapPanel _breadcrumbPanel;
        private CheckBox _compactCheck;
        private TextBlock _zoomLabel;
        private ScrollViewer _scrollViewer;
        private Canvas _canvas;
        private ScaleTransform _scaleTransform;

        // Panning state
        private bool _isPanning = false;
        private Point _panStart;
        private double _panStartH;
        private double _panStartV;

        public ChainFlowchartView(GameDatabase db, DecisionEngine engine, Action onReturnToMini)
        {
            _db = db;
            _engine = engine;
            _onReturnToMini = onReturnToMini;
            _ctx = new GameStateContext();
            Background = BgCanvas;
            BorderThickness = new Thickness(0);

            BuildLayout();
        }

        public string FocusType { get { return _focusType; } }
        public string FocusId { get { return _focusId; } }
        public bool IsReturnButtonVisible { get { return _backMiniBtn != null && _backMiniBtn.Visibility == Visibility.Visible; } }

        public void SetReturnButtonVisible(bool visible)
        {
            if (_backMiniBtn != null)
                _backMiniBtn.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }

        public void FocusOn(string focusType, string focusId, GameStateContext ctx)
        {
            if (ctx != null) _ctx = ctx;
            string entry = focusType + "|" + focusId;
            if (_history.Count == 0 || _history[_history.Count - 1] != entry)
            {
                _history.Remove(entry);
                _history.Add(entry);
                while (_history.Count > 6) _history.RemoveAt(0);
            }
            _focusType = focusType;
            _focusId = focusId;
            RenderGraph();
        }

        public void RefreshContext(GameStateContext ctx)
        {
            _ctx = ctx;
            RenderGraph();
        }

        private void BuildLayout()
        {
            var dock = new DockPanel { LastChildFill = true };
            Child = dock;

            // Top Toolbar
            var topArea = new Border
            {
                Background = BgBar,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(10, 8, 10, 8)
            };
            DockPanel.SetDock(topArea, Dock.Top);
            var topStack = new StackPanel();
            topArea.Child = topStack;

            // Row 1: Return mini + search + quick chips
            var r1 = new DockPanel();
            _backMiniBtn = new Button
            {
                Content = Loc.Pick("⬅ 返回极简HUD", "⬅ Back to Mini HUD"),
                Background = MakeBrush("#2C2618"),
                Foreground = AccentGold,
                BorderBrush = AccentGold,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(9, 4, 9, 4),
                Margin = new Thickness(0, 0, 8, 0),
                Cursor = Cursors.Hand,
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                Visibility = Visibility.Collapsed
            };
            DockPanel.SetDock(_backMiniBtn, Dock.Left);
            _backMiniBtn.Click += (s, e) => { if (_onReturnToMini != null) _onReturnToMini(); };
            r1.Children.Add(_backMiniBtn);

            _searchBox = new TextBox
            {
                Background = MakeBrush("#11151D"),
                Foreground = TextMuted,
                CaretBrush = AccentGold,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 5, 8, 5),
                FontSize = 12,
                Text = Loc.Pick("搜索任意建筑或物资（如：面包店、雨水磨坊、面粉、饼干、木桶、简易工具）...", "Search any building or good (e.g., Bakery, Rain Mill, Flour, Biscuits, Barrels, Simple Tools)...")
            };
            string placeholder = _searchBox.Text;
            _searchBox.GotFocus += (s, e) => { if (_searchBox.Text == placeholder) { _searchBox.Text = ""; _searchBox.Foreground = TextPrimary; } };
            _searchBox.LostFocus += (s, e) => { if (string.IsNullOrWhiteSpace(_searchBox.Text)) { _searchBox.Text = placeholder; _searchBox.Foreground = TextMuted; } };
            _searchBox.TextChanged += (s, e) => UpdateSearchDropdown(placeholder);
            r1.Children.Add(_searchBox);
            topStack.Children.Add(r1);

            // Quick chips
            var chips = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            string[][] presets = new string[][] {
                new[] { "Building", "Bakery", Loc.Pick("面包店", "Bakery") },
                new[] { "Building", "Rain Mill", Loc.Pick("雨水磨坊", "Rain Mill") },
                new[] { "Good", "[Crafting] Flour", Loc.Pick("面粉", "Flour") },
                new[] { "Good", "[Food Processed] Biscuits", Loc.Pick("饼干", "Biscuits") },
                new[] { "Good", "[Food Processed] Pie", Loc.Pick("馅饼", "Pie") },
                new[] { "Good", "[Food Processed] Pickled Goods", Loc.Pick("腌制品", "Pickled Goods") },
                new[] { "Good", "[Vessel] Barrels", Loc.Pick("木桶", "Barrels") },
                new[] { "Good", "[Vessel] Pottery", Loc.Pick("陶器", "Pottery") },
                new[] { "Good", "[Tools] Simple Tools", Loc.Pick("简易工具", "Simple Tools") },
                new[] { "Good", "[Needs] Coats", Loc.Pick("外衣", "Coats") }
            };
            foreach (var pr in presets)
            {
                string pt = pr[0];
                string pid = pr[1];
                var btn = new Button
                {
                    Content = pr[2],
                    Background = BgNode,
                    Foreground = TextPrimary,
                    BorderBrush = BorderSubtle,
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(7, 2, 7, 2),
                    Margin = new Thickness(0, 0, 5, 3),
                    FontSize = 11.5,
                    Cursor = Cursors.Hand
                };
                btn.Click += (s, e) => FocusOn(pt, pid, _ctx);
                chips.Children.Add(btn);
            }
            topStack.Children.Add(chips);

            // Search dropdown
            _searchResults = new ListBox
            {
                MaxHeight = 135,
                Background = MakeBrush("#141A24"),
                BorderBrush = BorderSubtle,
                Foreground = TextPrimary,
                Visibility = Visibility.Collapsed,
                Margin = new Thickness(0, 4, 0, 0)
            };
            _searchResults.PreviewMouseLeftButtonUp += (s, e) =>
            {
                var item = _searchResults.SelectedItem as ListBoxItem;
                if (item != null && item.Tag is string)
                {
                    string[] parts = ((string)item.Tag).Split(new[] { '|' }, 2);
                    _searchResults.Visibility = Visibility.Collapsed;
                    _searchBox.Text = "";
                    FocusOn(parts[0], parts[1], _ctx);
                }
            };
            topStack.Children.Add(_searchResults);

            // Row 2: Breadcrumb + Legend + Controls
            var r2 = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            var rightCtrl = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(rightCtrl, Dock.Right);

            _compactCheck = new CheckBox
            {
                Content = Loc.Pick("精简旁支", "Compact"),
                IsChecked = true,
                Foreground = TextPrimary,
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0)
            };
            _compactCheck.Checked += (s, e) => { _compactBranches = true; RenderGraph(); };
            _compactCheck.Unchecked += (s, e) => { _compactBranches = false; RenderGraph(); };
            rightCtrl.Children.Add(_compactCheck);

            var zmOut = MakeMiniBtn("➖");
            zmOut.Click += (s, e) => SetZoom(_zoom - 0.12);
            rightCtrl.Children.Add(zmOut);

            _zoomLabel = new TextBlock { Text = "100%", Foreground = AccentGold, FontSize = 11.5, Margin = new Thickness(5, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
            rightCtrl.Children.Add(_zoomLabel);

            var zmIn = MakeMiniBtn("➕");
            zmIn.Click += (s, e) => SetZoom(_zoom + 0.12);
            rightCtrl.Children.Add(zmIn);

            var zmReset = MakeMiniBtn(Loc.Pick("重置视图", "Reset View"));
            zmReset.Margin = new Thickness(5, 0, 0, 0);
            zmReset.Click += (s, e) => { SetZoom(1.0); _scrollViewer.ScrollToHome(); };
            rightCtrl.Children.Add(zmReset);

            r2.Children.Add(rightCtrl);

            var leftInfo = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _breadcrumbPanel = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            leftInfo.Children.Add(_breadcrumbPanel);
            leftInfo.Children.Add(new TextBlock
            {
                Text = Loc.Pick(
                    "   │   ━━ 🟢已通  ━━ 🟡库存/保底  ┅┅ 🔴断链缺口  ━━ ⚪备选（点击节点钻取 · 拖动画布平移 · Ctrl+滚轮缩放）",
                    "   │   ━━ 🟢Ready  ━━ 🟡Stock/Starter  ┅┅ 🔴Broken  ━━ ⚪Locked (Click node to drill · Drag to pan · Ctrl+Wheel zoom)"),
                FontSize = 10.5,
                Foreground = TextMuted,
                VerticalAlignment = VerticalAlignment.Center
            });
            r2.Children.Add(leftInfo);
            topStack.Children.Add(r2);

            dock.Children.Add(topArea);

            // Canvas + ScrollViewer
            _scaleTransform = new ScaleTransform(1.0, 1.0);
            _canvas = new Canvas
            {
                Background = BgCanvas,
                LayoutTransform = _scaleTransform,
                Width = 1320,
                Height = 560
            };

            _scrollViewer = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = BgCanvas,
                Content = _canvas
            };

            // Mouse drag panning
            _scrollViewer.PreviewMouseLeftButtonDown += (s, e) =>
            {
                if (e.OriginalSource == _canvas || e.OriginalSource == _scrollViewer)
                {
                    _isPanning = true;
                    _panStart = e.GetPosition(_scrollViewer);
                    _panStartH = _scrollViewer.HorizontalOffset;
                    _panStartV = _scrollViewer.VerticalOffset;
                    _scrollViewer.CaptureMouse();
                    _scrollViewer.Cursor = Cursors.Hand;
                }
            };
            _scrollViewer.PreviewMouseMove += (s, e) =>
            {
                if (_isPanning)
                {
                    Point cur = e.GetPosition(_scrollViewer);
                    _scrollViewer.ScrollToHorizontalOffset(_panStartH - (cur.X - _panStart.X));
                    _scrollViewer.ScrollToVerticalOffset(_panStartV - (cur.Y - _panStart.Y));
                }
            };
            _scrollViewer.PreviewMouseLeftButtonUp += (s, e) =>
            {
                if (_isPanning)
                {
                    _isPanning = false;
                    _scrollViewer.ReleaseMouseCapture();
                    _scrollViewer.Cursor = Cursors.Arrow;
                }
            };
            _scrollViewer.PreviewMouseWheel += (s, e) =>
            {
                if (Keyboard.Modifiers == ModifierKeys.Control)
                {
                    SetZoom(_zoom + (e.Delta > 0 ? 0.1 : -0.1));
                    e.Handled = true;
                }
            };

            dock.Children.Add(_scrollViewer);
        }

        private void SetZoom(double val)
        {
            _zoom = Math.Max(0.55, Math.Min(1.6, val));
            _scaleTransform.ScaleX = _zoom;
            _scaleTransform.ScaleY = _zoom;
            _zoomLabel.Text = Math.Round(_zoom * 100) + "%";
        }

        private void UpdateSearchDropdown(string placeholder)
        {
            string q = (_searchBox.Text ?? "").Trim();
            if (q.Length == 0 || q == placeholder)
            {
                _searchResults.Visibility = Visibility.Collapsed;
                return;
            }
            string ql = q.ToLowerInvariant();
            _searchResults.Items.Clear();

            foreach (var b in _db.Buildings.Where(x => x.IsActive && (x.ZhName.ToLowerInvariant().Contains(ql) || x.EnName.ToLowerInvariant().Contains(ql))).Take(7))
            {
                string label = Loc.IsEn
                    ? ("[" + b.KindEn + "] " + b.EnName)
                    : ("[" + b.KindZh + "] " + b.ZhName + " (" + b.EnName + ")");
                _searchResults.Items.Add(new ListBoxItem { Content = label, Tag = "Building|" + b.Id, Foreground = TextPrimary, Padding = new Thickness(6, 3, 6, 3) });
            }
            foreach (var g in _db.Goods.Where(x => x.ZhName.ToLowerInvariant().Contains(ql) || x.EnName.ToLowerInvariant().Contains(ql)).Take(7))
            {
                string label = Loc.IsEn
                    ? ("[Good] " + g.EnName)
                    : ("[物资] " + g.ZhName + " (" + g.EnName + ")");
                _searchResults.Items.Add(new ListBoxItem { Content = label, Tag = "Good|" + g.Id, Foreground = TextPrimary, Padding = new Thickness(6, 3, 6, 3) });
            }
            _searchResults.Visibility = _searchResults.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void RenderBreadcrumbs()
        {
            _breadcrumbPanel.Children.Clear();
            _breadcrumbPanel.Children.Add(new TextBlock { Text = "🕘 ", Foreground = AccentGold, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center });
            for (int i = 0; i < _history.Count; i++)
            {
                string[] parts = _history[i].Split(new[] { '|' }, 2);
                string label = parts[0] == "Good" ? _db.GoodName(parts[1]) : _db.BuildingName(parts[1]);
                if (i > 0)
                    _breadcrumbPanel.Children.Add(new TextBlock { Text = " › ", Foreground = TextMuted, FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
                string pt = parts[0];
                string pid = parts[1];
                bool isLast = (i == _history.Count - 1);
                var b = new Button
                {
                    Content = label,
                    Background = Brushes.Transparent,
                    Foreground = isLast ? AccentGold : TextPrimary,
                    BorderThickness = new Thickness(0),
                    FontWeight = isLast ? FontWeights.Bold : FontWeights.Normal,
                    FontSize = 11.5,
                    Padding = new Thickness(2, 0, 2, 0),
                    Cursor = Cursors.Hand
                };
                b.Click += (s, e) => FocusOn(pt, pid, _ctx);
                _breadcrumbPanel.Children.Add(b);
            }
        }

        // Public static builder so --self-test can verify graph structure directly!
        public static ChainFlowGraphData BuildGraphData(
            GameDatabase db,
            DecisionEngine engine,
            GameStateContext ctx,
            string focusType,
            string focusId,
            bool compact)
        {
            var data = new ChainFlowGraphData();
            var unlocked = ctx.EffectiveUnlockedBuildings();
            int maxBranch = compact ? 4 : 8;
            int maxSub = compact ? 3 : 6;

            if (focusType == "Building")
            {
                BuildingInfo b;
                if (!db.BuildingsById.TryGetValue(focusId, out b)) return data;
                var ev = engine.EvaluateBuilding(b.Id, ctx);

                var center = new ChainFlowNode
                {
                    Key = "C",
                    Column = 2,
                    NodeKind = "Building",
                    RefId = b.Id,
                    Title = "🎯 " + b.DisplayName,
                    Subtitle = b.KindName + Loc.Pick(" · 评级 ", " · Tier ") + ev.Tier + " (" + ev.TotalScore + Loc.Pick("分)", ")"),
                    BadgeText = ev.IsBrokenChain ? Loc.Pick("断链/受限", "Broken/Blocked") : (ev.IsRescueLink ? Loc.Pick("逆向救活", "Rescues Chain") : (unlocked.Contains(b.Id) ? Loc.Pick("已解锁", "Unlocked") : Loc.Pick("候选", "Candidate"))),
                    StatusColor = ev.TierColorHex,
                    IsCenter = true,
                    IsBroken = ev.IsBrokenChain,
                    Width = 204,
                    Height = 68
                };
                data.Nodes.Add(center);

                // Col 1: Input slots (deduped by best representative goodId) & Col 0: Upstream sources
                var seenSlotGood = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var r in b.Recipes)
                {
                    foreach (var slot in r.InputSlots)
                    {
                        if (slot.Count == 0) continue;
                        string bestG = slot[0].GoodId;
                        double bestSc = -1;
                        GoodAvailability bestAv = null;
                        foreach (var ga in slot)
                        {
                            var av = engine.EvaluateGoodAvailability(ga.GoodId, ctx);
                            if (av.Score > bestSc) { bestSc = av.Score; bestG = ga.GoodId; bestAv = av; }
                        }
                        if (!seenSlotGood.Add(bestG)) continue;
                        if (data.Nodes.Count(n => n.Column == 1) >= (compact ? 6 : 12)) break;

                        string colHex = bestAv.Score >= 0.75 ? "#2ECC71" : (bestAv.Score > 0 ? "#F39C12" : "#E74C3C");
                        bool isBrk = bestAv.Score < 0.36;
                        string sKey = "IN_" + bestG;
                        string sub = slot.Count > 1
                            ? (Loc.Pick("可选: ", "Alt: ") + string.Join("/", slot.Select(x => db.GoodName(x.GoodId)).Take(3)) + (slot.Count > 3 ? "…" : ""))
                            : (Loc.Pick("库存 ", "Stock ") + ctx.GetStorage(bestG));
                        data.Nodes.Add(new ChainFlowNode
                        {
                            Key = sKey,
                            Column = 1,
                            NodeKind = "Good",
                            RefId = bestG,
                            Title = bestAv.StatusTag + " " + db.GoodName(bestG) + " ×" + slot.First(x => x.GoodId == bestG).Amount,
                            Subtitle = sub,
                            StatusColor = colHex,
                            IsBroken = isBrk,
                            Clickable = true
                        });
                        data.Edges.Add(new ChainFlowEdge { FromKey = sKey, ToKey = "C", ColorHex = colHex, Dashed = isBrk });

                        // Col 0: top upstream producers / nodes for this input good
                        int addedUp = 0;
                        List<GameDatabase.ProducerRef> prods;
                        if (db.ProducersByGood.TryGetValue(bestG, out prods))
                        {
                            var ordered = prods
                                .OrderByDescending(p => unlocked.Contains(p.Building.Id) ? 1 : 0)
                                .ThenBy(p => p.Building.IsFallbackStarter() ? 1 : 0)
                                .ThenByDescending(p => p.Recipe.Stars)
                                .ToList();
                            foreach (var p in ordered)
                            {
                                if (addedUp >= (compact ? 2 : 4)) break;
                                string uKey = "UP_" + bestG + "_" + p.Building.Id;
                                bool own = unlocked.Contains(p.Building.Id);
                                string uCol = own ? "#2ECC71" : "#4A5875";
                                data.Nodes.Add(new ChainFlowNode
                                {
                                    Key = uKey,
                                    Column = 0,
                                    NodeKind = "Building",
                                    RefId = p.Building.Id,
                                    Title = (own ? "🟢 " : "⚪ ") + p.Building.DisplayName,
                                    Subtitle = p.Building.KindName + " " + GameDatabase.StarsStr(p.Recipe.Stars) + (own ? Loc.Pick(" · 已解锁", " · Unlocked") : ""),
                                    StatusColor = uCol,
                                    IsDimmed = !own,
                                    Clickable = true,
                                    Height = 48
                                });
                                data.Edges.Add(new ChainFlowEdge { FromKey = uKey, ToKey = sKey, ColorHex = own ? "#2ECC71" : (isBrk ? "#E74C3C" : "#5B6985"), Dashed = !own && isBrk });
                                addedUp++;
                            }
                        }
                    }
                }

                // If farm / gatherer / extractor has no workshop inputs, show terrain/node in Col 1
                if (data.Nodes.Count(n => n.Column == 1) == 0)
                {
                    if (b.RequiresFertileSoil)
                    {
                        bool ok = ctx.DiscoveredFertileSoilCount >= 4;
                        data.Nodes.Add(new ChainFlowNode
                        {
                            Key = "TERR_SOIL",
                            Column = 1,
                            NodeKind = "MapNode",
                            Title = (ok ? "🟢 " : "🔴 ") + Loc.Pick("肥沃土壤 (" + ctx.DiscoveredFertileSoilCount + "格)", "Fertile Soil (" + ctx.DiscoveredFertileSoilCount + ")"),
                            Subtitle = ok ? Loc.Pick("地形满足建造要求", "Terrain requirement met") : Loc.Pick("地形受限，暂无肥土", "Blocked, no fertile soil"),
                            StatusColor = ok ? "#2ECC71" : "#E74C3C",
                            IsBroken = !ok
                        });
                        data.Edges.Add(new ChainFlowEdge { FromKey = "TERR_SOIL", ToKey = "C", ColorHex = ok ? "#2ECC71" : "#E74C3C", Dashed = !ok });
                    }
                    else if (b.RequiresSpring)
                    {
                        int sc = ctx.DiscoveredSprings.Values.Sum(x => x.Count);
                        bool ok = sc > 0;
                        data.Nodes.Add(new ChainFlowNode
                        {
                            Key = "TERR_SPR",
                            Column = 1,
                            NodeKind = "MapNode",
                            Title = (ok ? "🟢 " : "🔴 ") + Loc.Pick("雨水间歇泉 (" + sc + "处)", "Rainwater Geyser (" + sc + ")"),
                            Subtitle = ok ? Loc.Pick("已探明泉眼可建泵", "Geyser discovered") : Loc.Pick("暂未发现间歇泉", "No geyser discovered"),
                            StatusColor = ok ? "#2ECC71" : "#E74C3C",
                            IsBroken = !ok
                        });
                        data.Edges.Add(new ChainFlowEdge { FromKey = "TERR_SPR", ToKey = "C", ColorHex = ok ? "#2ECC71" : "#E74C3C", Dashed = !ok });
                    }
                }

                // Col 3: Output recipes & Col 4: Race needs / downstream consumers / active events
                var outRecipes = b.Recipes.Concat(b.GatherRecipes).Take(compact ? 6 : 12).ToList();
                foreach (var r in outRecipes)
                {
                    string oKey = "OUT_" + r.Id;
                    var diag = ev.RecipeDiags.FirstOrDefault(d => d.RecipeId == r.Id);
                    bool brk = diag != null && diag.IsBroken;
                    int rawB = 0;
                    ctx.RawGoodsProductionBonus.TryGetValue(r.OutputGoodId, out rawB);
                    string oCol = brk ? "#E74C3C" : "#E0B354";
                    data.Nodes.Add(new ChainFlowNode
                    {
                        Key = oKey,
                        Column = 3,
                        NodeKind = "Good",
                        RefId = r.OutputGoodId,
                        Title = (brk ? "🔴 " : "▶ ") + db.GoodName(r.OutputGoodId) + " " + GameDatabase.StarsStr(r.Stars),
                        Subtitle = Loc.Pick("产出 ×", "Yield ×") + r.OutputAmount + (rawB > 0 ? Loc.Pick(" (⚡+" + rawB + "加成)", " (⚡+" + rawB + " bonus)") : "") + " · " + r.ProductionTime + "s",
                        StatusColor = oCol,
                        IsBroken = brk,
                        Clickable = true
                    });
                    data.Edges.Add(new ChainFlowEdge { FromKey = "C", ToKey = oKey, ColorHex = oCol, Dashed = brk });

                    int addedDown = 0;
                    List<GameDatabase.RaceNeedRef> rns;
                    if (db.RaceNeedsByGood.TryGetValue(r.OutputGoodId, out rns))
                    {
                        foreach (var rn in rns.OrderByDescending(x => ctx.RacePopulation.ContainsKey(x.Race.Id) && ctx.RacePopulation[x.Race.Id] > 0 ? 1 : 0))
                        {
                            if (addedDown >= maxSub) break;
                            int pop = 0;
                            ctx.RacePopulation.TryGetValue(rn.Race.Id, out pop);
                            if (compact && pop <= 0) continue;
                            string dKey = "DR_" + r.Id + "_" + rn.Race.Id;
                            string extra = pop > 0 ? (pop + Loc.Pick("人", " pop")) : Loc.Pick("不在本局", "Not present");
                            RaceLiveState rls;
                            if (pop > 0 && ctx.RaceStates.TryGetValue(rn.Race.Id, out rls) && rls.GapToRepThreshold > 0 && rls.GapToRepThreshold <= 8.5)
                                extra += Loc.Pick(" 🏆差", " 🏆-") + rls.GapToRepThreshold.ToString("0.0");
                            data.Nodes.Add(new ChainFlowNode
                            {
                                Key = dKey,
                                Column = 4,
                                NodeKind = "Race",
                                Title = (pop > 0 ? "👤 " : "⚪ ") + rn.Race.DisplayName + " +" + rn.Need.ResolveBonus + Loc.Pick("士气", " Res"),
                                Subtitle = extra,
                                StatusColor = pop > 0 ? "#2ECC71" : "#4A5875",
                                IsDimmed = pop <= 0,
                                Height = 46
                            });
                            data.Edges.Add(new ChainFlowEdge { FromKey = oKey, ToKey = dKey, ColorHex = pop > 0 ? "#2ECC71" : "#4A5875" });
                            addedDown++;
                        }
                    }

                    // Active consumer workshops if still room
                    List<GameDatabase.ConsumerRef> cons;
                    if (addedDown < maxSub && db.ConsumersByGood.TryGetValue(r.OutputGoodId, out cons))
                    {
                        foreach (var cn in cons.OrderByDescending(c => unlocked.Contains(c.Building.Id) ? 1 : 0))
                        {
                            if (addedDown >= maxSub) break;
                            bool own = unlocked.Contains(cn.Building.Id);
                            string cKey = "DC_" + r.Id + "_" + cn.Building.Id + "_" + addedDown;
                            data.Nodes.Add(new ChainFlowNode
                            {
                                Key = cKey,
                                Column = 4,
                                NodeKind = "Building",
                                RefId = cn.Building.Id,
                                Title = (own ? "🟢 " : "⚪ ") + cn.Building.DisplayName,
                                Subtitle = cn.IsInstitution ? (Loc.Pick("服务:", "Service: ") + cn.ServedNeed.DisplayNeed) : (Loc.Pick("制:", "Makes: ") + db.GoodName(cn.Recipe.OutputGoodId)),
                                StatusColor = own ? "#3498DB" : "#4A5875",
                                IsDimmed = !own,
                                Clickable = true,
                                Height = 46
                            });
                            data.Edges.Add(new ChainFlowEdge { FromKey = oKey, ToKey = cKey, ColorHex = own ? "#3498DB" : "#4A5875" });
                            addedDown++;
                        }
                    }
                }
            }
            else // Good focus
            {
                GoodInfo g;
                if (!db.GoodsById.TryGetValue(focusId, out g)) return data;
                var av = engine.EvaluateGoodAvailability(g.Id, ctx);
                string cCol = av.Score >= 0.75 ? "#2ECC71" : (av.Score > 0 ? "#F39C12" : "#E74C3C");

                data.Nodes.Add(new ChainFlowNode
                {
                    Key = "C",
                    Column = 2,
                    NodeKind = "Good",
                    RefId = g.Id,
                    Title = "🎯 " + g.DisplayName,
                    Subtitle = g.DisplayCategory + Loc.Pick(" · 库存 ", " · Stock ") + ctx.GetStorage(g.Id),
                    StatusColor = cCol,
                    IsCenter = true,
                    IsBroken = av.Score == 0,
                    Width = 204,
                    Height = 68
                });

                // Col 1: Direct producers & map nodes
                int addedP = 0;
                List<GameDatabase.ProducerRef> prods;
                if (db.ProducersByGood.TryGetValue(g.Id, out prods))
                {
                    var ordered = prods
                        .OrderByDescending(p => unlocked.Contains(p.Building.Id) ? 1 : 0)
                        .ThenBy(p => p.Building.IsFallbackStarter() ? 1 : 0)
                        .ThenByDescending(p => p.Recipe.Stars)
                        .ToList();
                    foreach (var p in ordered)
                    {
                        if (addedP >= maxBranch) break;
                        bool own = unlocked.Contains(p.Building.Id);
                        string pKey = "P_" + p.Building.Id + "_" + addedP;
                        string pCol = own ? "#2ECC71" : "#4A5875";
                        data.Nodes.Add(new ChainFlowNode
                        {
                            Key = pKey,
                            Column = 1,
                            NodeKind = "Building",
                            RefId = p.Building.Id,
                            Title = (own ? "🟢 " : "⚪ ") + p.Building.DisplayName + " " + GameDatabase.StarsStr(p.Recipe.Stars),
                            Subtitle = p.Building.KindName + (own ? Loc.Pick(" · 已解锁", " · Unlocked") : Loc.Pick(" · 未解锁", " · Locked")),
                            StatusColor = pCol,
                            IsDimmed = !own,
                            Clickable = true
                        });
                        data.Edges.Add(new ChainFlowEdge { FromKey = pKey, ToKey = "C", ColorHex = own ? "#2ECC71" : "#5B6985", Dashed = !own && av.Score == 0 });

                        // Col 0: Tier-2 inputs for this producer
                        var seenIn = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        int addedI = 0;
                        foreach (var slot in p.Recipe.InputSlots)
                        {
                            if (addedI >= (compact ? 2 : 3)) break;
                            string firstG = slot[0].GoodId;
                            if (!seenIn.Add(firstG)) continue;
                            var subAv = engine.EvaluateGoodAvailability(firstG, ctx);
                            string iKey = "I_" + pKey + "_" + firstG;
                            string iCol = subAv.Score >= 0.75 ? "#2ECC71" : (subAv.Score > 0 ? "#F39C12" : "#E74C3C");
                            data.Nodes.Add(new ChainFlowNode
                            {
                                Key = iKey,
                                Column = 0,
                                NodeKind = "Good",
                                RefId = firstG,
                                Title = subAv.StatusTag + " " + db.GoodName(firstG),
                                Subtitle = slot.Count > 1 ? Loc.Pick("等" + slot.Count + "种可选", slot.Count + " options") : (Loc.Pick("库存 ", "Stock ") + ctx.GetStorage(firstG)),
                                StatusColor = iCol,
                                IsBroken = subAv.Score < 0.36,
                                Clickable = true,
                                Height = 46
                            });
                            data.Edges.Add(new ChainFlowEdge { FromKey = iKey, ToKey = pKey, ColorHex = iCol, Dashed = subAv.Score < 0.36 });
                            addedI++;
                        }
                        addedP++;
                    }
                }

                // Col 3: Direct Race needs & Consumer buildings
                int addedD = 0;
                List<GameDatabase.RaceNeedRef> rns;
                if (db.RaceNeedsByGood.TryGetValue(g.Id, out rns))
                {
                    foreach (var rn in rns.OrderByDescending(x => ctx.RacePopulation.ContainsKey(x.Race.Id) && ctx.RacePopulation[x.Race.Id] > 0 ? 1 : 0))
                    {
                        if (addedD >= (compact ? 3 : 6)) break;
                        int pop = 0;
                        ctx.RacePopulation.TryGetValue(rn.Race.Id, out pop);
                        string rKey = "RN_" + rn.Race.Id;
                        data.Nodes.Add(new ChainFlowNode
                        {
                            Key = rKey,
                            Column = 3,
                            NodeKind = "Race",
                            Title = (pop > 0 ? "👤 " : "⚪ ") + rn.Race.DisplayName + " +" + rn.Need.ResolveBonus + Loc.Pick("士气", " Res"),
                            Subtitle = pop > 0 ? Loc.Pick("本局在场 " + pop + " 人", pop + " present") : Loc.Pick("不在本局", "Not present"),
                            StatusColor = pop > 0 ? "#E0B354" : "#4A5875",
                            IsDimmed = pop <= 0,
                            Height = 46
                        });
                        data.Edges.Add(new ChainFlowEdge { FromKey = "C", ToKey = rKey, ColorHex = pop > 0 ? "#E0B354" : "#4A5875" });
                        addedD++;
                    }
                }

                List<GameDatabase.ConsumerRef> cons;
                if (db.ConsumersByGood.TryGetValue(g.Id, out cons))
                {
                    int addedC = 0;
                    foreach (var cn in cons.OrderByDescending(c => unlocked.Contains(c.Building.Id) ? 1 : 0))
                    {
                        if (addedC >= maxBranch) break;
                        bool own = unlocked.Contains(cn.Building.Id);
                        string dKey = "CB_" + cn.Building.Id + "_" + addedC;
                        string outG = cn.IsInstitution ? "" : cn.Recipe.OutputGoodId;
                        data.Nodes.Add(new ChainFlowNode
                        {
                            Key = dKey,
                            Column = 3,
                            NodeKind = "Building",
                            RefId = cn.Building.Id,
                            Title = (own ? "🟢 " : "⚪ ") + cn.Building.DisplayName,
                            Subtitle = cn.IsInstitution ? (Loc.Pick("服务:", "Service: ") + cn.ServedNeed.DisplayNeed) : (Loc.Pick("制:", "Makes: ") + db.GoodName(outG) + " " + GameDatabase.StarsStr(cn.Recipe.Stars)),
                            StatusColor = own ? "#2ECC71" : "#4A5875",
                            IsDimmed = !own,
                            Clickable = true
                        });
                        data.Edges.Add(new ChainFlowEdge { FromKey = "C", ToKey = dKey, ColorHex = own ? "#2ECC71" : "#5B6985" });

                        // Col 4: Tier-2 output good
                        if (!string.IsNullOrEmpty(outG))
                        {
                            string t2Key = "T2_" + dKey;
                            data.Nodes.Add(new ChainFlowNode
                            {
                                Key = t2Key,
                                Column = 4,
                                NodeKind = "Good",
                                RefId = outG,
                                Title = "▶ " + db.GoodName(outG),
                                Subtitle = GameDatabase.StarsStr(cn.Recipe.Stars) + Loc.Pick(" 终端成品", " End Product"),
                                StatusColor = "#3498DB",
                                Clickable = true,
                                Height = 46
                            });
                            data.Edges.Add(new ChainFlowEdge { FromKey = dKey, ToKey = t2Key, ColorHex = own ? "#3498DB" : "#4A5875" });
                        }
                        addedC++;
                    }
                }
            }

            // Layout 5 columns centered vertically
            double[] colX = new double[] { 24, 286, 548, 822, 1084 };
            double vGap = 14;
            double maxH = 500;
            for (int col = 0; col < 5; col++)
            {
                var cNodes = data.Nodes.Where(n => n.Column == col).ToList();
                if (cNodes.Count == 0) continue;
                double totalH = cNodes.Sum(n => n.Height) + Math.Max(0, cNodes.Count - 1) * vGap;
                if (totalH + 80 > maxH) maxH = totalH + 80;
            }
            for (int col = 0; col < 5; col++)
            {
                var cNodes = data.Nodes.Where(n => n.Column == col).ToList();
                if (cNodes.Count == 0) continue;
                double totalH = cNodes.Sum(n => n.Height) + Math.Max(0, cNodes.Count - 1) * vGap;
                double y = Math.Max(36, (maxH - totalH) / 2.0);
                foreach (var n in cNodes)
                {
                    n.X = colX[col];
                    n.Y = y;
                    y += n.Height + vGap;
                }
            }

            data.CanvasWidth = 1320;
            data.CanvasHeight = maxH + 40;
            return data;
        }

        private void RenderGraph()
        {
            RenderBreadcrumbs();
            _canvas.Children.Clear();

            var data = BuildGraphData(_db, _engine, _ctx, _focusType, _focusId, _compactBranches);
            _canvas.Width = data.CanvasWidth;
            _canvas.Height = data.CanvasHeight;

            // Column headers
            string[] headers = _focusType == "Building"
                ? new[] { Loc.Pick("上游来源建筑", "Upstream Sources"), Loc.Pick("所需原料槽", "Input Slots"), Loc.Pick("当前建筑", "Selected Building"), Loc.Pick("产出配方", "Output Recipes"), Loc.Pick("受益种族 / 下游", "Species / Consumers") }
                : new[] { Loc.Pick("二级上游原料", "Tier-2 Inputs"), Loc.Pick("直接来源建筑/采集", "Direct Producers"), Loc.Pick("当前物资", "Selected Good"), Loc.Pick("直接消费/下游工坊", "Direct Consumers"), Loc.Pick("二级终端成品", "End Products") };
            double[] colX = new double[] { 24, 286, 548, 822, 1084 };
            for (int i = 0; i < 5; i++)
            {
                var h = new TextBlock
                {
                    Text = headers[i],
                    FontSize = 11.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = TextMuted,
                    Width = 192,
                    TextAlignment = TextAlignment.Center
                };
                Canvas.SetLeft(h, colX[i]);
                Canvas.SetTop(h, 10);
                _canvas.Children.Add(h);
            }

            var nodeMap = data.Nodes.ToDictionary(n => n.Key);

            // Draw Bezier edges first (under nodes)
            foreach (var ed in data.Edges)
            {
                ChainFlowNode f, t;
                if (!nodeMap.TryGetValue(ed.FromKey, out f) || !nodeMap.TryGetValue(ed.ToKey, out t)) continue;

                double x1 = f.X + f.Width;
                double y1 = f.Y + f.Height / 2.0;
                double x2 = t.X;
                double y2 = t.Y + t.Height / 2.0;
                double dx = (x2 - x1) * 0.5;

                var pg = new PathGeometry();
                var pf = new PathFigure { StartPoint = new Point(x1, y1), IsClosed = false };
                pf.Segments.Add(new BezierSegment(new Point(x1 + dx, y1), new Point(x2 - dx, y2), new Point(x2 - 5, y2), true));
                pg.Figures.Add(pf);

                var stroke = MakeBrush(ed.ColorHex);
                var path = new Path
                {
                    Data = pg,
                    Stroke = stroke,
                    StrokeThickness = (f.IsCenter || t.IsCenter) ? 2.4 : 1.6,
                    Opacity = ed.Dashed ? 0.95 : 0.78
                };
                if (ed.Dashed)
                    path.StrokeDashArray = new DoubleCollection { 4, 3 };
                _canvas.Children.Add(path);

                // Arrow head
                var arrow = new Polygon
                {
                    Points = new PointCollection { new Point(x2, y2), new Point(x2 - 7, y2 - 4), new Point(x2 - 7, y2 + 4) },
                    Fill = stroke,
                    Opacity = 0.9
                };
                _canvas.Children.Add(arrow);
            }

            // Draw Nodes
            foreach (var n in data.Nodes)
            {
                var borderBrush = MakeBrush(n.StatusColor);
                var card = new Border
                {
                    Width = n.Width,
                    Height = n.Height,
                    Background = n.IsCenter ? BgCenter : BgNode,
                    BorderBrush = borderBrush,
                    BorderThickness = new Thickness(n.IsCenter ? 2.2 : 1.3),
                    CornerRadius = new CornerRadius(n.IsCenter ? 10 : 7),
                    Padding = new Thickness(8, 5, 8, 5),
                    Opacity = n.IsDimmed ? 0.74 : 1.0,
                    Cursor = n.Clickable ? Cursors.Hand : Cursors.Arrow
                };

                var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                sp.Children.Add(new TextBlock
                {
                    Text = n.Title,
                    FontSize = n.IsCenter ? 14 : 12,
                    FontWeight = FontWeights.Bold,
                    Foreground = n.IsCenter ? AccentGold : TextPrimary,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                if (!string.IsNullOrEmpty(n.Subtitle))
                {
                    sp.Children.Add(new TextBlock
                    {
                        Text = n.Subtitle,
                        FontSize = 10.5,
                        Foreground = n.IsBroken ? MakeBrush("#FF8A80") : TextMuted,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        Margin = new Thickness(0, 1, 0, 0)
                    });
                }
                if (n.IsCenter && !string.IsNullOrEmpty(n.BadgeText))
                {
                    sp.Children.Add(new TextBlock
                    {
                        Text = Loc.Pick("状态：", "Status: ") + n.BadgeText,
                        FontSize = 10.5,
                        Foreground = borderBrush,
                        FontWeight = FontWeights.SemiBold,
                        Margin = new Thickness(0, 2, 0, 0)
                    });
                }
                card.Child = sp;

                if (n.Clickable && !string.IsNullOrEmpty(n.RefId))
                {
                    string capturedKind = n.NodeKind;
                    string capturedId = n.RefId;
                    card.MouseEnter += (s, e) => { card.BorderBrush = AccentGold; card.Opacity = 1.0; };
                    card.MouseLeave += (s, e) => { card.BorderBrush = borderBrush; card.Opacity = n.IsDimmed ? 0.74 : 1.0; };
                    card.MouseLeftButtonUp += (s, e) => FocusOn(capturedKind, capturedId, _ctx);
                }

                Canvas.SetLeft(card, n.X);
                Canvas.SetTop(card, n.Y);
                _canvas.Children.Add(card);
            }
        }

        private static Button MakeMiniBtn(string text)
        {
            return new Button
            {
                Content = text,
                Background = BgNode,
                Foreground = TextPrimary,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(6, 2, 6, 2),
                FontSize = 11,
                Cursor = Cursors.Hand
            };
        }

        private static Brush MakeBrush(string hex)
        {
            try { return (Brush)new BrushConverter().ConvertFromString(hex); }
            catch { return Brushes.Gray; }
        }
    }
}
