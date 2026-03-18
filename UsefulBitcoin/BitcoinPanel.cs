using Cysharp.Threading.Tasks;
using Duckov.BlackMarkets;    // BlackMarket
using Duckov.Economy;         // Cost (Pay/Return)
using Duckov.UI;              // NotificationText
using ItemStatsSystem;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace UsefulBitcoin
{
    /// <summary>
    /// “Bitcoin Panel”：用 bitcoin(388) 兑换 8 个固定道具。
    /// 支付：Cost(items) -> Pay()；返还：实例化物品 -> SendToPlayerStorage。
    /// </summary>
    
    [Serializable]
    public class BitcoinOffer
    {
        public int itemId;       // 目标物品 ID
        public int priceBTC;     // 所需 Bitcoin 数量
        public int outAmount;    // 兑换数量
    }
    public class BitcoinPanel : MonoBehaviour
    {
        public struct UISkin
        {
            public GameObject entryTemplate;
            public Sprite cardSprite, buttonSprite;
            public Color  cardColor,  buttonBuy;

            // Grid 参数（从 Supply 复制）
            public Vector2 cellSize;
            public Vector2 spacing;
            public RectOffset padding;
            public GridLayoutGroup.Corner startCorner;
            public GridLayoutGroup.Axis   startAxis;
            public int    constraintCount;

            // 列表容器 Rect（从 Supply 的 Entries 容器复制）
            public Vector2 list_anchorMin, list_anchorMax, list_pivot, list_sizeDelta, list_anchoredPos;
        }

        UISkin _skin;

        // ===== 可配置区域 =====
        // 支付货币：bitcoin
        const int SRC_BITCOIN = 388;

        // 顶部安全边距，避免与 Tab 重叠（你反馈的“标题顶到 Tab 上”在此修正）
        const float TOP_MARGIN = 96f;
        // // 让列表整体再向下挪动这么多像素（你可改 120/140 等）
        // const float LIST_Y_OFFSET = 20f;

        // 每个报价项：目标物品ID、单次兑换需要的bitcoin数量、每次返还的目标数量（支持非1:1）
        // static readonly (int dstId, int priceBTC, int outAmount)[] OFFERS =
        // {
        //     // (885, 1, 1),   // 示例：刘涛 x1，花费1个BTC
        //     // (46,  5, 10),  // 示例：现金道具 x10，花费5个BTC（随便举例）
        //     (885, 1, 1),
        //     (46, 1, 1),
        //     (1174, 3, 1),
        //     (1175, 5, 1),
        //     (1176, 3, 1),
        //     (827, 10, 1),
        //     (828, 15, 1),
        //     (1254, 25, 1),
        // };
        // 配置文件路径（可改为 Duckov 自带的 ModData 文件夹）
        static readonly string CONFIG_PATH = System.IO.Path.Combine(
            System.IO.Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location),
            "config.ini"
        );
        // 用户目录
        static readonly string USER_DIR = System.IO.Path.GetDirectoryName(CONFIG_PATH);


        // 缓存的兑换表
        static List<BitcoinOffer> _offers = new List<BitcoinOffer>();

        // 默认八项（用于第一次生成配置文件或文件损坏时）
        static readonly BitcoinOffer[] DEFAULT_OFFERS = new BitcoinOffer[]
        {
            new BitcoinOffer{ itemId = 885,  priceBTC = 1,  outAmount = 1 },
            new BitcoinOffer{ itemId = 46,   priceBTC = 1,  outAmount = 1 },
            new BitcoinOffer{ itemId = 1174, priceBTC = 2,  outAmount = 1 },
            new BitcoinOffer{ itemId = 1176, priceBTC = 3,  outAmount = 1 },
            new BitcoinOffer{ itemId = 1182, priceBTC = 5, outAmount = 1 },
            new BitcoinOffer{ itemId = 1175, priceBTC = 10,  outAmount = 1 },
            new BitcoinOffer{ itemId = 827,  priceBTC = 10, outAmount = 1 },
            new BitcoinOffer{ itemId = 828,  priceBTC = 15, outAmount = 1 },
        };

        long _lastBitcoinCount = -1;
        float _checkTimer = 0f;

        // =====================

        BlackMarket _market;

        // 顶部文案
        TextMeshProUGUI _title;
        TextMeshProUGUI _desc;

        // 列表根节点
        RectTransform _listRoot;

        // 运行时 UI：每个 Entry 的刷新委托
        readonly List<Action> _refreshers = new List<Action>();

        public static void LoadOffersFromConfig()
        {
            try
            {
                if (System.IO.File.Exists(CONFIG_PATH))
                {
                    var lines = System.IO.File.ReadAllLines(CONFIG_PATH);
                    var list = ParseIniOffers(lines);
                    if (list.Count > 0)
                    {
                        _offers = list.Take(8).ToList();
                        UnityEngine.Debug.Log($"[UsefulBitcoin] Loaded {_offers.Count} offers from INI config.");
                        return;
                    }
                }

                // 文件不存在或无效 → 写入默认配置
                _offers = new List<BitcoinOffer>(DEFAULT_OFFERS);
                WriteDefaultIniConfig();
                UnityEngine.Debug.Log($"[UsefulBitcoin] Created default config at {CONFIG_PATH}");
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogError($"[UsefulBitcoin] Failed to load INI config: {e}");
                _offers = new List<BitcoinOffer>(DEFAULT_OFFERS);
            }
        }

        static List<BitcoinOffer> ParseIniOffers(string[] lines)
        {
            var offers = new List<BitcoinOffer>();
            BitcoinOffer current = null;

            foreach (var raw in lines)
            {
                var line = raw.Trim();
                if (string.IsNullOrEmpty(line) || line.StartsWith(";") || line.StartsWith("#"))
                    continue; // 注释或空行

                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    if (current != null) offers.Add(current);
                    current = new BitcoinOffer();
                    continue;
                }

                var kv = line.Split(new char[] { '=' }, 2);
                if (kv.Length != 2 || current == null) continue;
                var key = kv[0].Trim().ToLower();
                var val = kv[1].Trim();

                switch (key)
                {
                    case "itemid":
                        int.TryParse(val, out current.itemId);
                        break;
                    case "pricebtc":
                        int.TryParse(val, out current.priceBTC);
                        break;
                    case "outamount":
                        int.TryParse(val, out current.outAmount);
                        break;
                }
            }

            if (current != null) offers.Add(current);
            return offers;
        }

        static void WriteDefaultIniConfig()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("; UsefulBitcoin 配置文件");
            sb.AppendLine("; 前 8 条生效，每条一个 Offer 区块");
            sb.AppendLine();

            for (int i = 0; i < DEFAULT_OFFERS.Length; i++)
            {
                var o = DEFAULT_OFFERS[i];
                sb.AppendLine($"[Offer{i+1}]");
                sb.AppendLine($"itemId={o.itemId}");
                sb.AppendLine($"priceBTC={o.priceBTC}");
                sb.AppendLine($"outAmount={o.outAmount}");
                sb.AppendLine();
            }

            System.IO.File.WriteAllText(CONFIG_PATH, sb.ToString(), System.Text.Encoding.UTF8);
        }

        public void Setup(BlackMarket market, UISkin skin)
        {
            LoadOffersFromConfig();
            _market = market;
            _skin = skin;
            BuildUI();
            RefreshAll();
            _lastBitcoinCount = ItemUtilities.GetItemCount(SRC_BITCOIN);
            _active = true;
            UniTask.Void(RunBitcoinWatcher);
        }

        bool _active;
        void OnEnable()
        {
            _active = true;
            _checkTimer = 0f;
            try
            {
                ItemUtilities.OnPlayerItemOperation -= RefreshAll; // 先移除
                ItemUtilities.OnPlayerItemOperation += RefreshAll;
            }
            catch { }
            RepositionListStable().Forget();
        }
        void OnDisable()
        {
            _active = false;
            ItemUtilities.OnPlayerItemOperation -= RefreshAll;
        }

        void BuildUI()
        {
            // 背景占满
            var rt = gameObject.GetComponent<RectTransform>() ?? gameObject.AddComponent<RectTransform>();
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero;

            // 标题（横向拉伸，左右各 16px 内边距）
            _title = MakeTMPStretch("Title", 28, -TOP_MARGIN, 40);

            // 描述（横向拉伸，左右各 16px 内边距）
            _desc  = MakeTMPStretch("Desc", 22, -TOP_MARGIN - 44f, 0); // 高度给 0，后面按内容自适应
            _desc.alignment = TextAlignmentOptions.TopLeft;

            // ★ 关键：让 TMP 首帧就按照内容决定高度
            var fit = _desc.gameObject.AddComponent<ContentSizeFitter>();
            fit.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            
            // ------------------------------------------------------
            // 🔧 添加右上角“打开配置文件夹”按钮
            // ------------------------------------------------------
            var openBtnGO = new GameObject("OpenConfigButton", typeof(RectTransform), typeof(Image), typeof(Button));
            openBtnGO.transform.SetParent(transform, false);
            var rtOpen = (RectTransform)openBtnGO.transform;

            // 按钮位置：右上角
            rtOpen.anchorMin = new Vector2(1, 1);
            rtOpen.anchorMax = new Vector2(1, 1);
            rtOpen.pivot     = new Vector2(1, 1);
            rtOpen.anchoredPosition = new Vector2(-16, -TOP_MARGIN); // 距离右上角 16px，和标题对齐
            rtOpen.sizeDelta = new Vector2(180, 36);

            // 背景样式
            var openImg = openBtnGO.GetComponent<Image>();
            if (_skin.buttonSprite != null) { openImg.sprite = _skin.buttonSprite; openImg.type = Image.Type.Sliced; }
            openImg.color = new Color(0.7f, 0.85f, 1f, 0.8f);

            var openBtn = openBtnGO.GetComponent<Button>();
            openBtn.transition = Selectable.Transition.ColorTint;

            // 文本
            var lbl = NewTMP(openBtnGO.transform, "Label", 18, TextAlignmentOptions.Center, new Color(0.1f, 0.2f, 0.3f, 1f));
            var rtLbl = (RectTransform)lbl.transform;
            rtLbl.anchorMin = Vector2.zero; rtLbl.anchorMax = Vector2.one;
            rtLbl.offsetMin = rtLbl.offsetMax = Vector2.zero;
            lbl.text = "🛠 打开配置文件夹";

            // 点击行为
            openBtn.onClick.RemoveAllListeners();
            openBtn.onClick.AddListener(() =>
            {
                try
                {
                    // 确保路径存在
                    if (!System.IO.Directory.Exists(USER_DIR))
                        System.IO.Directory.CreateDirectory(USER_DIR);

                    // 打开系统文件夹（Windows）
                    System.Diagnostics.Process.Start("explorer.exe", USER_DIR);
                    NotificationText.Push("已打开 UsefulBitcoin 配置文件夹，修改 config.ini 后重启游戏生效");
                }
                catch (Exception e)
                {
                    UnityEngine.Debug.LogError($"[UsefulBitcoin] 打开配置文件夹失败: {e}");
                    NotificationText.Push("打开配置文件夹失败，请手动前往 SteamLibrary\\steamapps\\workshop\\content\\3167020 修改 config.ini");
                }
            });

            // —— Entries 容器：直接用 Supply 的 Rect 对齐（尺寸就不会小一圈了）——
            var listGO = new GameObject("Entries", typeof(RectTransform), typeof(GridLayoutGroup));
            listGO.transform.SetParent(transform, false);
            _listRoot = (RectTransform)listGO.transform;
            _listRoot.anchorMin       = _skin.list_anchorMin;
            _listRoot.anchorMax       = _skin.list_anchorMax;
            _listRoot.pivot           = _skin.list_pivot;
            _listRoot.sizeDelta       = _skin.list_sizeDelta;
            _listRoot.anchoredPosition= _skin.list_anchoredPos;

            // // ✅ 固定为“顶部拉伸”坐标系，然后整体下移 LIST_Y_OFFSET 像素
            // _listRoot.anchorMin = new Vector2(0, 1);
            // _listRoot.anchorMax = new Vector2(1, 1);
            // _listRoot.pivot     = new Vector2(0, 1);
            // _listRoot.anchoredPosition = new Vector2(
            //     16f,                                     // 与左右边距一致
            //     _listRoot.anchoredPosition.y - LIST_Y_OFFSET
            // );

            var grid = listGO.GetComponent<GridLayoutGroup>();
            grid.startCorner  = _skin.startCorner;
            grid.startAxis    = _skin.startAxis;         // 横向优先
            grid.constraint   = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = _skin.constraintCount; // =4
            grid.cellSize     = _skin.cellSize;          // 与 Supply 一致
            grid.spacing      = _skin.spacing;
            grid.padding      = _skin.padding;

            foreach (var offer in _offers)
            {
                CreateEntry(offer.itemId, offer.priceBTC, offer.outAmount);
            }

            // 立即定位一次 + 下一帧再确认一次（首帧就正确）
            RepositionListStable().Forget();
            UniTask.Void(async () => { await UniTask.NextFrame(); RepositionListStable().Forget(); });
        }

        TextMeshProUGUI MakeTMPStretch(string name, int fontSize, float topY, float fixedHeight)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(transform, false);

            var rt = (RectTransform)go.transform;
            // ★ 横向拉伸到父节点左右边（有真实宽度）
            rt.anchorMin = new Vector2(0, 1);
            rt.anchorMax = new Vector2(1, 1);
            rt.pivot     = new Vector2(0, 1);
            rt.anchoredPosition = new Vector2(0, topY);
            rt.sizeDelta = new Vector2(0, fixedHeight); // 宽度由 anchor 决定，高度我们给一个初值
            // 左右内边距
            rt.offsetMin = new Vector2(16, rt.offsetMin.y);
            rt.offsetMax = new Vector2(-16, rt.offsetMax.y);

            var tmp = go.AddComponent<TextMeshProUGUI>();
            tmp.font = TMP_Settings.defaultFontAsset;
            if (tmp.font != null) tmp.fontMaterial = tmp.font.material;
            tmp.fontSize = fontSize;
            tmp.alignment = TextAlignmentOptions.Left;
            tmp.raycastTarget = false;
            return tmp;
        }


        void CreateEntry(int dstId, int priceBTC, int outAmount)
        {
            // 1) 克隆一张“空卡片”：只保留根上那张背景 Image
            var card = _skin.entryTemplate
                ? Instantiate(_skin.entryTemplate, _listRoot)
                : new GameObject("BTCEntry", typeof(RectTransform), typeof(Image));
            card.name = $"BTCEntry_{dstId}";
            card.SetActive(true);

            // 根背景
            var bg = card.GetComponent<Image>();
            if (bg != null && _skin.cardSprite != null)
            {
                bg.sprite = _skin.cardSprite;
                bg.type   = Image.Type.Sliced;
                bg.color  = _skin.cardColor;
                bg.raycastTarget = false;
            }

            // —— 把模板下的所有子物体删掉（防止“樱桃/徽章/自动预览/旧按钮”等残留）——
            for (int i = card.transform.childCount - 1; i >= 0; --i)
                Destroy(card.transform.GetChild(i).gameObject);

            // 2) 重新构建我们自己的内容（左上：标题+说明；中：图标；下：按钮）
            var meta = ItemAssetsCollection.GetMetaData(dstId);

            // 标题（左上）
            var title = NewTMP(card.transform, "Title", 22, TextAlignmentOptions.Left);
            var rtTitle = (RectTransform)title.transform;
            rtTitle.anchorMin = rtTitle.anchorMax = new Vector2(0, 1);
            rtTitle.pivot = new Vector2(0, 1);
            rtTitle.anchoredPosition = new Vector2(12, -10);
            rtTitle.sizeDelta = new Vector2(0, 26);
            title.enableWordWrapping = false;
            title.text = meta.DisplayName;

            // 说明/价格（标题下方）
            var sub = NewTMP(card.transform, "Sub", 18, TextAlignmentOptions.Left, new Color(0.35f,0.35f,0.35f,1));
            var rtSub = (RectTransform)sub.transform;
            rtSub.anchorMin = rtSub.anchorMax = new Vector2(0, 1);
            rtSub.pivot = new Vector2(0, 1);
            rtSub.anchoredPosition = new Vector2(12, -38);
            rtSub.sizeDelta = new Vector2(0, 22);
            sub.enableWordWrapping = false;
            sub.text = $"{priceBTC} x Bitcoin  →  {meta.DisplayName} x{outAmount}";

            // 中间图标（居中）
            var icon = NewImage(card.transform, "Icon");
            var rtIcon = (RectTransform)icon.transform;
            rtIcon.anchorMin = rtIcon.anchorMax = new Vector2(0.5f, 0.5f);
            rtIcon.pivot = new Vector2(0.5f, 0.5f);
            rtIcon.anchoredPosition = new Vector2(0, -4); // 稍微往下给上方文字让位
            rtIcon.sizeDelta = new Vector2(120, 120);
            icon.preserveAspect = true;
            icon.sprite = GetItemIconSprite(meta);
            icon.enabled = icon.sprite != null;

            // 底部居中“购买”按钮
            var btnGo = new GameObject("Buy", typeof(RectTransform), typeof(Image), typeof(Button));
            btnGo.transform.SetParent(card.transform, false);
            var rtBtn = (RectTransform)btnGo.transform;
            rtBtn.anchorMin = rtBtn.anchorMax = new Vector2(0.5f, 0);
            rtBtn.pivot = new Vector2(0.5f, 0);
            rtBtn.sizeDelta = new Vector2(108, 36);
            rtBtn.anchoredPosition = new Vector2(0, 10);

            var btnImg = btnGo.GetComponent<Image>();
            if (_skin.buttonSprite != null) { btnImg.sprite = _skin.buttonSprite; btnImg.type = Image.Type.Sliced; }
            btnImg.color = _skin.buttonBuy;

            var btn = btnGo.GetComponent<Button>();
            btn.transition = Selectable.Transition.ColorTint;

            var btnLbl = NewTMP(btnGo.transform, "Label", 18, TextAlignmentOptions.Center, Color.white);
            var rtLbl = (RectTransform)btnLbl.transform;
            rtLbl.anchorMin = Vector2.zero; rtLbl.anchorMax = Vector2.one;
            rtLbl.offsetMin = Vector2.zero; rtLbl.offsetMax = Vector2.zero;
            btnLbl.text = "购买";

            // 交互状态 + 点击
            void Refresh()
            {
                long have = ItemUtilities.GetItemCount(SRC_BITCOIN);
                btn.interactable = have >= priceBTC;

                // 设置文字颜色
                btnLbl.color = btn.interactable ? Color.white : new Color(0.5f, 0.5f, 0.5f, 1f); // 灰色
            }
            _refreshers.Add(Refresh);

            btn.onClick.RemoveAllListeners();
            btn.onClick.AddListener(() => Exchange(dstId, priceBTC, outAmount, 1).Forget());

        }

        static Image NewImage(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            return go.GetComponent<Image>();
        }

        static TextMeshProUGUI NewTMP(Transform parent, string name, int fontSize,
            TextAlignmentOptions align, Color? color = null)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var tmp = go.AddComponent<TextMeshProUGUI>();
            tmp.fontSize = fontSize;
            tmp.alignment = align;
            tmp.raycastTarget = false;
            if (color.HasValue) tmp.color = color.Value;
            return tmp;
        }

        // —— 工具：找图标/文字；反射获取 Sprite ——
        static Image FindIconImage(GameObject root)
        {
            Image best = null; float bestScore = -1f;
            foreach (var img in root.GetComponentsInChildren<Image>(true))
            {
                if (img.GetComponent<Button>() != null) continue; // 跳过按钮底图
                var r = img.rectTransform.rect; float score = Mathf.Min(r.width, r.height);
                // 名字含 Icon 加分
                if (img.name.ToLower().Contains("icon")) score += 512;
                if (score > bestScore) { best = img; bestScore = score; }
            }
            return best;
        }

        static TextMeshProUGUI FindTMP(GameObject root, string[] preferNames)
        {
            TextMeshProUGUI best = null; int score = -1;
            foreach (var t in root.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                int s = 0; foreach (var n in preferNames) if (t.name.IndexOf(n, System.StringComparison.OrdinalIgnoreCase) >= 0) s += 2;
                if (s > score) { score = s; best = t; }
            }
            return best ?? root.GetComponentInChildren<TextMeshProUGUI>(true);
        }

        static Sprite GetItemIconSprite(ItemMetaData meta)
        {
            // 1) 先找公开属性/字段里的 Sprite
            var t = meta.GetType();
            foreach (var p in t.GetProperties(BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance))
                if (typeof(Sprite).IsAssignableFrom(p.PropertyType))
                    try { var sp = p.GetValue(meta) as Sprite; if (sp) return sp; } catch {}
            foreach (var f in t.GetFields(BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance))
                if (typeof(Sprite).IsAssignableFrom(f.FieldType))
                    try { var sp = f.GetValue(meta) as Sprite; if (sp) return sp; } catch {}
            return null;
        }

        async UniTaskVoid Exchange(int dstId, int priceBTC, int outAmount, int times)
        {
            if (_market == null || times <= 0) return;

            long need = (long)priceBTC * times;
            long have = ItemUtilities.GetItemCount(SRC_BITCOIN);
            if (have < need)
            {
                NotificationText.Push($"需要 Bitcoin x {need}，当前不足 (持有 {have})");
                return;
            }

            // 1）支付（只扣物品，不动金钱账号）：Pay(account=false, cash=false)
            // 参考 BlackMarket 的 Buy/Sell 也是通过 Cost.Pay/Return 完成交易流程。:contentReference[oaicite:2]{index=2}
            var pay = new Cost((SRC_BITCOIN, need));
            if (!pay.Pay(false, false))
            {
                NotificationText.Push("扣除 Bitcoin 失败");
                return;
            }

            // 2）返还：把目标物品放到玩家仓储（与商店/黑市返还一致，用 Return/或直接发仓储）
            // 这里直接实例化并入仓储，规避异步 Return 的任务锁排队。:contentReference[oaicite:3]{index=3}
            int totalOut = outAmount * times;
            while (totalOut-- > 0)
            {
                var item = ItemAssetsCollection.InstantiateSync(dstId);
                ItemUtilities.SendToPlayerStorage(item, true);
            }

            var dstName = ItemAssetsCollection.GetMetaData(dstId).DisplayName;
            NotificationText.Push($"兑换成功：获得 {dstName} x {outAmount * times}");
            RefreshAll();
        }

        async UniTaskVoid RepositionListStable(float extraPadding = 12f)
        {
            // 最多重试 8 帧，直到 _desc 有了非零高度
            for (int i = 0; i < 8; i++)
            {
                Canvas.ForceUpdateCanvases();
                _desc.ForceMeshUpdate();
                LayoutRebuilder.ForceRebuildLayoutImmediate(_desc.rectTransform);

                float h = Mathf.Max(_desc.preferredHeight, _desc.rectTransform.rect.height);
                if (h > 1f)
                {
                    // 统一列表为“顶部拉伸”
                    _listRoot.anchorMin = new Vector2(0, 1);
                    _listRoot.anchorMax = new Vector2(1, 1);
                    _listRoot.pivot     = new Vector2(0, 1);
                    _listRoot.sizeDelta = new Vector2(-32f, _skin.list_sizeDelta.y);

                    float yTop = -TOP_MARGIN - 44f - h - extraPadding;
                    _listRoot.anchoredPosition = new Vector2(16f, yTop);
                    return;
                }

                // 下一帧继续等
                await UniTask.NextFrame();
            }

            // 兜底：就按两行描述估个高度，保证不挡住
            float fallback = 2 * (_desc.fontSize + 6f);
            float yTop2 = -TOP_MARGIN - 44f - fallback - extraPadding;
            _listRoot.anchoredPosition = new Vector2(16f, yTop2);
        }

        void RefreshAll()
        {
            _title.text = "Bitcoin Panel";

            long have = ItemUtilities.GetItemCount(SRC_BITCOIN);
            var btc = ItemAssetsCollection.GetMetaData(SRC_BITCOIN);

            var sb = new StringBuilder();
            sb.AppendLine($"使用 {btc.DisplayName} 兑换固定道具（共 8 项）。不受黑市刷新影响，随时可来兑换。");
            sb.AppendLine($"当前持有：{have} x {btc.DisplayName}");
            _desc.text = sb.ToString();

            foreach (var r in _refreshers) r?.Invoke();

            RepositionListStable().Forget();
        }

        async UniTaskVoid RunBitcoinWatcher()
        {
            UnityEngine.Debug.Log("[UsefulBitcoin] Bitcoin watcher started.");
            long last = ItemUtilities.GetItemCount(SRC_BITCOIN);

            while (true)
            {
                await UniTask.Delay(TimeSpan.FromSeconds(0.5f));

                // 如果对象被销毁或禁用则退出循环
                if (this == null || gameObject == null)
                    break;

                long current = ItemUtilities.GetItemCount(SRC_BITCOIN);
                if (_active && current != last)
                {
                    last = current;
                    _lastBitcoinCount = current;
                    RefreshAll();
                    UnityEngine.Debug.Log($"[UsefulBitcoin] Detected Bitcoin count change: {current}");
                }
            }

            UnityEngine.Debug.Log("[UsefulBitcoin] Bitcoin watcher stopped.");
        }
    }
}
