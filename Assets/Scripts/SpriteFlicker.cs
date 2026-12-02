using UnityEngine;

namespace LoopRogue
{
    /// <summary>12-03 사용자 "촛불이나 횃불이 흔들리는 디테일이 필요함" - 벽 횃불·6층 촛불·불 붙은 제단 그림을 불꽃이 흔들리는 그림(EffectsHQ/flicker_*, 8장)으로 돌린다.
    /// 고퀄 그림체에서만(클래식은 Effects/flicker_* 가 없어 그대로). 그림마다 시작 장을 달리해 여러 개가 같이 흔들리지 않게.</summary>
    public class SpriteFlicker : MonoBehaviour
    {
        private const float Fps = 9f;
        private Sprite[] _frames;
        private SpriteRenderer _renderer;
        private float _time;

        public static void Attach(GameObject go, string fxName)
        {
            if (go == null)
                return;
            var frames = Fx.Frames(fxName);
            var renderer = go.GetComponent<SpriteRenderer>();
            if (frames.Length == 0 || renderer == null)
                return;
            var flicker = go.GetComponent<SpriteFlicker>();
            if (flicker == null)
                flicker = go.AddComponent<SpriteFlicker>();
            flicker._frames = frames;
            flicker._renderer = renderer;
            flicker._time = Random.value * frames.Length / Fps;
            renderer.sprite = frames[(int)(flicker._time * Fps) % frames.Length];
        }

        private void Update()
        {
            if (_renderer == null)
                return;
            _time += Time.deltaTime;
            _renderer.sprite = _frames[(int)(_time * Fps) % _frames.Length];
        }
    }
}
