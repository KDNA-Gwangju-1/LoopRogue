using UnityEngine;

namespace LoopRogue
{
    /// <summary>11-30 사용자: 고퀄 NPC가 바닥에 붙은 스티커처럼 떠 보임 -> NPC 발밑 그림자(고퀄일 때만, 몹·용사는 없음).
    /// 정렬 -9 = 바닥(-10) 위, 벽(-8) 아래 - 벽 블록 위로는 그림자가 비치지 않는다(사용자 요청).
    /// 발 위치·폭은 지금 그림체 세트의 대기 첫 장 테두리에서 잡고, 그림체를 바꾸면 다시 만든다.</summary>
    public class NpcShadow : MonoBehaviour
    {
        private const int SortingOrder = -9;
        private const float WidthRatio = 0.85f;  // 몸 폭 대비
        private const float MaxCellWidth = 0.9f; // 한 칸을 넘지 않게
        private static readonly Color Inner = new Color(0.03f, 0.02f, 0.05f, 0.55f);
        private static readonly Color Outer = new Color(0.03f, 0.02f, 0.05f, 0.3f);

        private string _setName;
        private SpriteRenderer _body;
        private SpriteRenderer _shadow;
        private GameSettings.ArtStyle _art;
        private bool _built;

        public static void Attach(SpriteRenderer body, string setName)
        {
            if (body == null)
                return;
            var go = new GameObject("NpcShadow");
            go.transform.SetParent(body.transform, false);
            var shadow = go.AddComponent<NpcShadow>();
            shadow._setName = setName;
            shadow._body = body;
            shadow._shadow = go.AddComponent<SpriteRenderer>();
            shadow._shadow.sortingLayerID = body.sortingLayerID;
            shadow._shadow.sortingOrder = SortingOrder;
            shadow.Rebuild();
        }

        private void LateUpdate()
        {
            if (!_built || _art != GameSettings.Art)
                Rebuild();
            if (_shadow != null && _body != null)
                _shadow.enabled = _body.enabled && _body.gameObject.activeInHierarchy && GameSettings.Art == GameSettings.ArtStyle.HighQuality;
        }

        private void Rebuild()
        {
            _art = GameSettings.Art;
            _built = true;
            var first = SpriteAnimator.FirstFrame(_setName);
            if (first == null || GameSettings.Art != GameSettings.ArtStyle.HighQuality)
            {
                _shadow.sprite = null;
                return;
            }
            var ppu = first.pixelsPerUnit;
            var b = first.bounds; // 꽉 맞춘 테두리(투명 여백 제외)
            var cellLocal = GridConstants.CellSize / Mathf.Max(0.0001f, Mathf.Abs(_body.transform.lossyScale.x));
            var widthUnits = Mathf.Min(b.size.x * WidthRatio, cellLocal * MaxCellWidth);
            var w = Mathf.Max(6, Mathf.RoundToInt(widthUnits * ppu));
            var h = Mathf.Max(3, Mathf.RoundToInt(w * 0.32f));
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            var px = new Color[w * h];
            for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                {
                    var dx = (x + 0.5f - w / 2f) / (w / 2f);
                    var dy = (y + 0.5f - h / 2f) / (h / 2f);
                    var d = dx * dx + dy * dy;
                    px[y * w + x] = d < 0.45f ? Inner : d < 1f ? Outer : Color.clear;
                }
            tex.SetPixels(px);
            tex.Apply();
            _shadow.sprite = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), ppu);
            transform.localPosition = new Vector3(b.center.x, b.min.y + 1f / ppu, 0f);
        }
    }
}
