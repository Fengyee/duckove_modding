using System;
using System.Reflection;
using Cysharp.Threading.Tasks;
using Duckov.BlackMarkets;
using Duckov.BlackMarkets.UI;
using Duckov.Modding;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace UsefulBitcoin
{
    public class ModBehaviour : Duckov.Modding.ModBehaviour
    {
        Button _btnDemand, _btnSupply, _btnBitcoin;
        DemandPanel _demand;
        SupplyPanel _supply;
        BlackMarketView _view;
        FieldInfo _fiDemandPanel, _fiSupplyPanel, _fiBtnDemand, _fiBtnSupply;
        BitcoinPanel _bitcoinPanel;

        // 记录已经挂载到哪个 BlackMarketView 实例（场景切换/关闭再开，实例会变）
        int _attachedViewId = -1;

        void Start() => InvokeRepeating(nameof(TryInjectOnce), 1f, 1f);

        void TryInjectOnce()
        {
            var view = BlackMarketView.Instance;
            if (view == null || BlackMarket.Instance == null) return;

            // —— 是否需要重新注入？（实例变化/组件丢失/被销毁）——
            bool needReattach =
                _attachedViewId != view.GetInstanceID() ||
                _btnBitcoin == null || (_btnBitcoin && _btnBitcoin.Equals(null)) ||
                _bitcoinPanel == null || (_bitcoinPanel && _bitcoinPanel.Equals(null)) ||
                _btnSupply == null || _btnDemand == null;

            if (!needReattach) return;

            // 清空旧引用（避免误用已销毁对象）
            _btnDemand = _btnSupply = _btnBitcoin = null;
            _demand = null; _supply = null; _bitcoinPanel = null;

            _view = view;

            // 反射拿到私有引用（按钮与两个已有面板）
            var t = typeof(BlackMarketView);
            _fiDemandPanel = t.GetField("demandPanel", BindingFlags.NonPublic | BindingFlags.Instance);
            _fiSupplyPanel = t.GetField("supplyPanel", BindingFlags.NonPublic | BindingFlags.Instance);
            _fiBtnDemand  = t.GetField("btn_demandPanel", BindingFlags.NonPublic | BindingFlags.Instance);
            _fiBtnSupply  = t.GetField("btn_supplyPanel", BindingFlags.NonPublic | BindingFlags.Instance);

            _demand = (DemandPanel)_fiDemandPanel.GetValue(_view);
            _supply = (SupplyPanel)_fiSupplyPanel.GetValue(_view);
            _btnDemand = (Button)_fiBtnDemand.GetValue(_view);
            _btnSupply = (Button)_fiBtnSupply.GetValue(_view);

            if (_demand == null || _supply == null || _btnDemand == null || _btnSupply == null)
            {
                Debug.LogError("[UsefulBitcoin] 找不到黑市面板或按钮，注入失败。");
                return;
            }

            // --- 创建 Bitcoin 面板，与 Demand/Supply 平级 ---
            var panelGO = new GameObject("BitcoinPanel", typeof(RectTransform));
            panelGO.transform.SetParent(_demand.transform.parent, false);
            var rt = (RectTransform)panelGO.transform;
            var refRT = _demand.GetComponent<RectTransform>();
            rt.anchorMin = refRT.anchorMin; rt.anchorMax = refRT.anchorMax;
            rt.pivot = refRT.pivot; rt.sizeDelta = refRT.sizeDelta; rt.anchoredPosition = refRT.anchoredPosition;
            panelGO.transform.SetSiblingIndex(_demand.transform.GetSiblingIndex());
            panelGO.SetActive(false);

            // —— 取 Supply 的 Grid 和列表区域 Rect —— 
            var supplyGrid = _supply.GetComponentInChildren<GridLayoutGroup>(true);
            var supplyGridRT = supplyGrid ? supplyGrid.GetComponent<RectTransform>() : null;

            // 抠 Supply 的条目模板（保持你已有逻辑）
            GameObject supplyEntryTemplate = null;
            {
                var entryBtn = _supply.GetComponentInChildren<Button>(true);
                if (entryBtn) { supplyEntryTemplate = Instantiate(entryBtn.transform.parent.gameObject); supplyEntryTemplate.SetActive(false); }
                StripOverwritingBehaviours(supplyEntryTemplate);
            }

            // 皮肤（按钮/卡片底图）
            Sprite cardSprite = null, buttonSprite = null;
            Color  cardColor  = Color.white, buttonColor = Color.white;
            if (supplyEntryTemplate)
            {
                foreach (var img in supplyEntryTemplate.GetComponentsInChildren<Image>(true))
                {
                    if (img.GetComponent<Button>() != null) { buttonSprite = img.sprite; buttonColor = img.color; }
                    if (!cardSprite) { cardSprite = img.sprite; cardColor = img.color; }
                }
            }

            // —— 传给 BitcoinPanel：把 Supply 的 Grid 尺寸、间距、Padding 以及列表容器的 Rect 一起带过去 —— 
            _bitcoinPanel = panelGO.AddComponent<BitcoinPanel>();
            _bitcoinPanel.Setup(
                BlackMarket.Instance,
                new BitcoinPanel.UISkin {
                    entryTemplate   = supplyEntryTemplate,
                    cardSprite      = cardSprite,
                    cardColor       = cardColor,
                    buttonSprite    = buttonSprite,
                    buttonBuy       = buttonColor,

                    // 这几项是关键：让 Bitcoin 面板与 Supply 的列表区域“完全同款”
                    cellSize        = supplyGrid ? supplyGrid.cellSize : new Vector2(248,140),
                    spacing         = supplyGrid ? supplyGrid.spacing  : new Vector2(16,16),
                    padding         = supplyGrid ? supplyGrid.padding  : new RectOffset(0,0,0,0),
                    startCorner     = supplyGrid ? supplyGrid.startCorner : GridLayoutGroup.Corner.UpperLeft,
                    // 官方是“横向优先 + 固定 4 列”
                    startAxis       = GridLayoutGroup.Axis.Horizontal,
                    constraintCount = 4,

                    // 列表容器 Rect（对齐到 Supply 的 Entries 区域）
                    list_anchorMin      = supplyGridRT ? supplyGridRT.anchorMin      : new Vector2(0,1),
                    list_anchorMax      = supplyGridRT ? supplyGridRT.anchorMax      : new Vector2(1,1),
                    list_pivot          = supplyGridRT ? supplyGridRT.pivot          : new Vector2(0,1),
                    list_sizeDelta      = supplyGridRT ? supplyGridRT.sizeDelta      : new Vector2(-32,520),
                    list_anchoredPos    = supplyGridRT ? supplyGridRT.anchoredPosition: new Vector2(16,-236)
                }
            );

            // 2) 克隆“供给”按钮作为“Bitcoin”
            _btnBitcoin = UnityEngine.Object.Instantiate(_btnSupply, _btnSupply.transform.parent);
            _btnBitcoin.name = "btn_bitcoinPanel";
            StripOverwritingBehaviours(_btnBitcoin.gameObject);
            ReplaceAllTMPTexts(_btnBitcoin.gameObject, "Bitcoin");

            var layout = _btnSupply.transform.parent.GetComponent<HorizontalLayoutGroup>();
            if (layout != null)
            {
                _btnBitcoin.transform.SetSiblingIndex(_btnSupply.transform.GetSiblingIndex() + 1);
            }
            else
            {
                // 父节点无布局时，复制供给按钮的 RectTransform 并右移一格
                var rtBtn = _btnBitcoin.GetComponent<RectTransform>();
                var src = _btnSupply.GetComponent<RectTransform>();
                rtBtn.anchorMin = src.anchorMin;
                rtBtn.anchorMax = src.anchorMax;
                rtBtn.pivot     = src.pivot;
                rtBtn.sizeDelta = src.sizeDelta;
                rtBtn.anchoredPosition = src.anchoredPosition + new Vector2(rtBtn.sizeDelta.x + 16f, 0f);
            }

            // 3) 绑定 Tab 切换：互斥显示
            _btnBitcoin.onClick.RemoveAllListeners();
            _btnBitcoin.onClick.AddListener(() =>
            {
                _demand.gameObject.SetActive(false);
                _supply.gameObject.SetActive(false);
                _bitcoinPanel.gameObject.SetActive(true);
            });

            _btnDemand.onClick.AddListener(() =>
            {
                if (_bitcoinPanel) _bitcoinPanel.gameObject.SetActive(false);
                _demand.gameObject.SetActive(true);
                _supply.gameObject.SetActive(false);
            });

            _btnSupply.onClick.AddListener(() =>
            {
                if (_bitcoinPanel) _bitcoinPanel.gameObject.SetActive(false);
                _demand.gameObject.SetActive(false);
                _supply.gameObject.SetActive(true);
            });

            // 保障文本不会被本地化脚本改回去
            UniTask.Void(async () =>
            {
                await UniTask.Yield();
                ReplaceAllTMPTexts(_btnBitcoin.gameObject, "Bitcoin");
            });

            _attachedViewId = view.GetInstanceID();
            Debug.Log("[UsefulBitcoin] Bitcoin Panel 注入完成。");
        }

        static void ReplaceAllTMPTexts(GameObject go, string newText)
        {
            foreach (var t in go.GetComponentsInChildren<TextMeshProUGUI>(true)) t.text = newText;
            foreach (var t in go.GetComponentsInChildren<UnityEngine.UI.Text>(true)) t.text = newText;
        }

        // 禁用会把按钮文本改回“供给/需求”的脚本，但保留所有布局/渲染必需组件
        static void StripOverwritingBehaviours(GameObject go)
        {
            if (!go) return;
            // 必须保留的组件（用于排版/渲染）
            bool Keep(Type t) =>
                t == typeof(RectTransform) ||
                t == typeof(CanvasRenderer) ||
                t == typeof(Image) ||
                t == typeof(Button) ||
                t == typeof(LayoutElement) ||
                t == typeof(TextMeshProUGUI) ||
                t == typeof(UnityEngine.UI.Text) ||
                typeof(LayoutGroup).IsAssignableFrom(t) ||        // ← Horizontal/Vertical/GridLayoutGroup
                t == typeof(ContentSizeFitter) ||                 // ← 自适应
                t == typeof(Mask) || t == typeof(RectMask2D) ||   // ← 遮罩（不少面板用它裁剪）
                t.Name.Contains("Shadow") || t.Name.Contains("Outline"); // 可选：阴影描边

            foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb == null) continue;
                var t = mb.GetType();
                if (Keep(t)) continue;  // 这些必须保留

                // 仅禁用会“改文案/改绑定/替换内容”的脚本
                var n = t.FullName ?? t.Name;
                if (n.Contains("Localiz", StringComparison.OrdinalIgnoreCase) ||
                    n.Contains("I18N",    StringComparison.OrdinalIgnoreCase) ||
                    n.Contains("Demand",  StringComparison.OrdinalIgnoreCase) ||
                    n.Contains("Supply",  StringComparison.OrdinalIgnoreCase) ||
                    n.Contains("Tab",     StringComparison.OrdinalIgnoreCase) ||
                    n.Contains("Title",   StringComparison.OrdinalIgnoreCase) ||
                    n.Contains("Spawner", StringComparison.OrdinalIgnoreCase) ||
                    n.Contains("World",   StringComparison.OrdinalIgnoreCase) ||
                    n.Contains("Preview", StringComparison.OrdinalIgnoreCase) ||
                    n.Contains("ItemDisplay", StringComparison.OrdinalIgnoreCase) ||
                    n.Contains("Counter", StringComparison.OrdinalIgnoreCase) ||
                    n.Contains("Stack",   StringComparison.OrdinalIgnoreCase))
                {
                    mb.enabled = false;
                }
            }
        }
    }
}
