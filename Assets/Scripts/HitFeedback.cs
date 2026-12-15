using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace LoopRogue
{
    /// <summary>타격감 연출 모음 - 화면 흔들림(CameraShake), 맞은 쪽 번쩍임/찌그러짐과 때린 쪽 들이받기(ActorJuice),
    /// 처치 파편(DeathBurst), 효과음(SfxPlayer)을 상황별 한 줄 호출로 묶는다. 게임 로직(데미지/턴)은 전혀 안 건드리고
    /// 보이는 것과 들리는 것만 더한다. 자동 플레이 봇이 돌 때(DamagePopup.Suppressed)는 전부 건너뛴다 - 컴포넌트도 안 붙인다.</summary>
    public static class HitFeedback
    {
        private static readonly Color SpriteHitTint = new Color(1f, 0.45f, 0.45f);

        private static readonly Color PlayerHurtTint = new Color(1f, 0.35f, 0.35f);
        private const float BumpDistance = 0.28f; // 칸 크기 대비 비율
        private const float BossBumpDistance = 0.55f;
        private const float BossBumpDuration = 0.3f;

        public static bool Enabled => !DamagePopup.Suppressed;

        /// <summary>플레이어가 몹을 때렸을 때(죽었든 아니든 먼저 부른다).</summary>
        public static void OnPlayerHitEnemy(PlayerActor player, EnemyActor enemy, Vector2Int direction, bool isCritical, bool blocked = false, bool isSkill = false)
        {
            if (!Enabled)
                return;

            ActorJuice.Get(player).Bump(direction, BumpDistance);
            var juice = ActorJuice.Get(enemy);
            if (blocked)
            {
                // 방패에 막힘 - 번쩍임 대신 살짝만 찌그러지고 "깡" 소리.
                juice.Squish(0.06f);
                Fx.Play("hit_spark", enemy.transform.position, 0.6f, tint: new Color(0.75f, 0.8f, 0.9f));
                CameraShake.Shake(0.03f, 0.06f);
                SfxPlayer.Play(Sfx.Block);
                return;
            }
            juice.Flash(enemy.GetComponent<SpriteAnimator>() != null ? SpriteHitTint : Color.white); // 그림은 흰색 틴트면 티가 안 나서 붉게
            juice.Squish(isCritical ? 0.3f : 0.18f);

            // 베기 - 몹 자리에서 플레이어 쪽으로 살짝 당겨서, 때린 방향을 향하게(치명타는 크고 붉은 금빛).
            var cell = GridConstants.CellSize;
            var slashPos = enemy.transform.position - new Vector3(direction.x, direction.y, 0f) * cell * 0.2f;
            var graded = (isCritical ? "slash_crit_g" : "slash_g") + HeroLook.WeaponGrade; // 11-03 무기 등급별 베기(Effects/slash_g0~9, slash_crit_g0~9)
            if (isSkill && HeroLook.IsHq)
            {
                // 11-07 고퀄: 스킬(대시·회전·파동·유물 추가타 등)로 맞힌 몹마다 용사 몸에서 큰 일반 베기가 또 나가던 것 막음 - 스킬 이펙트가 따로 있으니 불꽃만
            }
            else if (PlayHqSlash(player, direction, isCritical))
            {
                // 고퀄 전용 베기를 띄웠으면 작은 베기는 건너뜀
            }
            else if (Fx.Play(graded, slashPos, isCritical ? 1.7f : 1.2f, Fx.Angle(direction)) == null)
                Fx.Play(isCritical ? "slash_crit" : "slash", slashPos, isCritical ? 1.7f : 1.2f, Fx.Angle(direction));
            Fx.Play("hit_spark", enemy.transform.position, isCritical ? 0.9f : 0.6f);

            CameraShake.Shake(isCritical ? 0.14f : 0.04f, isCritical ? 0.15f : 0.08f);
            SfxPlayer.PlayEnemyHit(enemy.TryGetComponent<SpriteAnimator>(out var hitAnim) ? hitAnim.SetName : null, isCritical); // 12-14 몹 재질별 타격음(파일 없으면 기존 Hit/Crit)
        }

        /// <summary>11-06 고퀄 그림체 전용 베기(Effects/hq_slash_g{등급}, pixelfx 바탕 + 등급별 연출, 가운데 = 용사 몸 가운데).
        /// 일반~영웅(0~3) pixelfx 등급색 베기만 / 전설(4) 금빛 호랑이 앞발이 날아가 할퀴고 검붉은 발톱 자국(pixelfx claw-swipe) /
        /// 신화(5) 붉은 용이 칼 궤적을 타고 날아 몹을 휘감음 / 고대(6) 하늘에서 고대 검 환영이 떨어져 룬 마법진에 꽂힘 /
        /// 초월(7) 몹 자리를 세 번 더 베어 공간이 찢어지고 깨짐 / 영원(8) 금빛 시계판·모래시계·무한, 12시에 번쩍하며 깨짐 /
        /// Unknown(9) 청록·분홍 갈라진 호 + 우주 마름모.
        /// 판 크기(192·256px)와 상관없이 그림 1칸 = 용사 그림 1칸(용사 64px = PlayerSpriteScale칸). 오른쪽을 보고 그린 그림이라
        /// 왼쪽은 좌우 뒤집고, 위·아래는 전용 판(_up/_down - 떨어지는 검·고정된 X자처럼 돌리면 안 되는 것)이 있으면 그대로, 없으면 돌린다.
        /// 그림이 없거나 고퀄이 아니면 false(예전 작은 베기).</summary>
        private static bool PlayHqSlash(PlayerActor player, Vector2Int direction, bool isCritical)
        {
            if (!HeroLook.IsHq)
                return false;
            var name = "hq_slash_g" + HeroLook.WeaponGrade;
            var angle = 0f;
            if (direction.y != 0)
            {
                var alt = name + (direction.y > 0 ? "_up" : "_down");
                if (Fx.Frames(alt).Length > 0)
                    name = alt;
                else
                    angle = direction.y > 0 ? 90f : -90f;
            }
            var frames = Fx.Frames(name);
            if (frames.Length == 0)
                return false;
            var size = PlayerActor.PlayerSpriteScale * frames[0].rect.width / 64f * (isCritical ? 1.15f : 1f);
            var fx = Fx.Play(name, player.transform.position, size, angle, fps: 30f, speed: Fx.Speed(name, 30f, HqSkillMaxSeconds));
            if (fx == null)
                return false;
            if (direction.x < 0)
            {
                var s = fx.transform.localScale;
                fx.transform.localScale = new Vector3(-Mathf.Abs(s.x), s.y, s.z);
            }
            return true;
        }

        /// <summary>몹이 죽는 순간 - Destroy 전에 불러야 색/위치를 읽을 수 있다.</summary>
        public static void OnEnemyKilled(EnemyActor enemy)
        {
            if (!Enabled)
                return;

            var renderer = enemy.GetComponent<SpriteRenderer>();
            var color = ActorJuice.BaseColorOf(enemy, renderer);
            // 사라지는 연기(몹 색으로 살짝 물들임) - 연기 그림이 있으면 사각형 파편은 조금만.
            var smokeTint = Color.Lerp(Color.white, color, 0.35f);
            var smoke = Fx.Play("death_smoke", enemy.transform.position, enemy.IsBoss ? 2.8f : 1.2f, tint: smokeTint);
            if (enemy.IsBoss)
            {
                DeathBurst.Spawn(enemy.transform.position, color, count: smoke != null ? 14 : 24, speed: 6f, size: 0.3f);
                CameraShake.Shake(0.4f, 0.45f);
                SfxPlayer.Play(Sfx.BossDown);
            }
            else
            {
                DeathBurst.Spawn(enemy.transform.position, color, count: smoke != null ? 5 : 10, speed: 4f, size: 0.18f);
                CameraShake.Shake(0.08f, 0.12f);
                SfxPlayer.Play(Sfx.Kill);
            }
        }

        /// <summary>몹 평타/궁수 사격에 플레이어가 맞았을 때. 붙어 있는 몹이면 플레이어 쪽으로 들이받는 모션도.</summary>
        public static void OnPlayerHurt(PlayerActor player, EnemyActor attacker)
        {
            if (!Enabled)
                return;

            var boss = attacker != null && attacker.IsBoss; // 보스 일반 공격은 더 크게 - 크게 들이받고, 큰 불꽃, 센 흔들림(10-15 사용자 "잘 보이게")
            if (attacker != null && attacker.IsAdjacentTo(player.GridPos))
            {
                // 3x3 보스는 가운데 칸에서 재면 (2,1) 같은 비스듬한 값이 나와서, 몸 밖으로 나간 축 쪽으로만 들이받는다
                var d = player.GridPos - attacker.GridPos;
                var dir = new Vector2Int(d.x > attacker.FootprintMax ? 1 : d.x < attacker.FootprintMin ? -1 : 0,
                                         d.y > attacker.FootprintMax ? 1 : d.y < attacker.FootprintMin ? -1 : 0);
                ActorJuice.Get(attacker).Bump(dir, boss ? BossBumpDistance : BumpDistance, boss ? BossBumpDuration : 0f);
            }
            ActorJuice.Get(player).Flash(PlayerHurtTint);
            Fx.Play("hit_spark", player.transform.position, boss ? 1.5f : 0.7f, tint: new Color(1f, 0.45f, 0.4f));
            CameraShake.Shake(boss ? 0.24f : 0.08f, boss ? 0.2f : 0.12f);
            SfxPlayer.Play(Sfx.Hurt);
            if (boss)
                SfxPlayer.Play(Sfx.Slam);
        }

        /// <summary>폭발병이 불을 붙였을 때 - 치익.</summary>
        public static void OnFuseLit(EnemyActor bomber)
        {
            if (!Enabled)
                return;

            ActorJuice.Get(bomber).Squish(0.25f);
            SfxPlayer.Play(Sfx.Fuse);
        }

        /// <summary>폭발 - 주황 파편 크게 + 화면 크게 흔들림 + 쾅. radius 1 = 3x3, 2 = 5x5(유물 "장인의 화약통").
        /// 11-09: 고퀄 = Effects/hq_bomb_3·hq_bomb_5(pixelfx, 판 가로 = 칸 수 + 1), 클래식 = explosion 을 범위에 맞춰 키움.</summary>
        public static void OnExplosion(Vector3 position, int radius = 1, bool sound = true) // sound=false: 호출부가 자기 소리를 따로 낸다(3층 수정 폭발 등)
        {
            if (!Enabled)
                return;

            var span = radius * 2 + 1;
            var hq = $"hq_bomb_{span}";
            var fire = HeroLook.IsHq && Fx.Frames(hq).Length > 0
                ? Fx.Play(hq, position, span + 1f, fps: 20f)
                : Fx.Play("explosion", position, span * 1.1f, fps: 16f); // 범위가 터지는 크기
            DeathBurst.Spawn(position, new Color(1f, 0.6f, 0.15f), count: (fire != null ? 10 : 22) * radius, speed: 8f * (0.5f + radius * 0.5f), size: 0.25f);
            CameraShake.Shake(0.3f + 0.1f * (radius - 1), 0.3f);
            if (sound)
                SfxPlayer.Play(Sfx.Explosion);
        }

        /// <summary>거미줄에 맞았을 때 - 하얗게 번쩍이고 끈적한 소리.</summary>
        public static void OnPlayerWebbed(PlayerActor player)
        {
            if (!Enabled)
                return;

            ActorJuice.Get(player).Flash(new Color(0.85f, 0.8f, 1f));
            // 묶여 있는 동안 몸에 거미줄(풀리거나 죽으면 사라짐) - 이미 감겨 있으면 하나만.
            if (player.transform.Find("Fx_web_bind") == null)
            {
                var web = Fx.Play("web_bind", player.transform.position, 1.1f, fps: 6f, loop: true, sortingOrder: 3, parent: player.transform);
                if (web != null)
                    web.KeepAlive = () => player != null && player.RootedTurns > 0 && !player.Stats.IsDead;
            }
            CameraShake.Shake(0.05f, 0.1f);
            SfxPlayer.Play(Sfx.Web);
        }

        /// <summary>보스 예고 공격이 발동하는 순간 - 피했어도 "쾅" 하는 느낌은 주고, 맞았으면 훨씬 크게.</summary>
        /// <param name="orbCenters">영혼 구체 중심들 - 있으면 구체마다 3x3 크기 그림(soul_orb)을 한 번, 없거나 그림이 없으면 칸마다.</param>
        /// <param name="stage">패턴 주인 층(10층 기사가 빌려 쓰면 변신한 보스의 층) - 같은 패턴도 보스마다 그림이 다르다.</param>
        public static void OnBossPatternResolved(PlayerActor player, bool hitPlayer, BossPatternType type, IEnumerable<Vector2Int> tiles,
            IReadOnlyList<Vector2Int> orbCenters = null, int stage = 0)
        {
            if (!Enabled)
                return;

            // 9층 리치 영혼 구체(10-19) - 해골 구체가 자라나 터지며 원혼이 흩어진다
            var orbsDrawn = false;
            if (type == BossPatternType.SoulOrbs && orbCenters != null && orbCenters.Count > 0 && Fx.Frames("soul_orb").Length > 0)
            {
                foreach (var c in orbCenters)
                    Fx.Play("soul_orb", new Vector3(c.x * GridConstants.CellSize, c.y * GridConstants.CellSize, 0f), 3f, fps: 14f, sortingOrder: 5);
                orbsDrawn = true;
            }

            // 패턴마다 칸 위에 터지는 그림(강타 = 흙·돌, 돌진 = 먼지, 십자 = 얼음 균열, 파동 = 포자, 저격 = 빛줄기, X자 = 보라 베기).
            // 10-19 보스끼리 같은 그림을 쓰던 것을 보스 전용으로(4층 점액, 5층 포자 구름, 6층 유령 화살, 8층 용암 균열·붉은 흙먼지, 9층 영혼 창) - 그림이 없으면 예전 것.
            string Own(string own, string old) => Fx.Frames(own).Length > 0 ? own : old;
            var name = type switch
            {
                BossPatternType.Slam => stage == 4 ? Own("slime_splash", "boss_slam") : "boss_slam",
                BossPatternType.Charge => stage == 8 ? Own("bull_charge", "boss_charge") : "boss_charge",
                BossPatternType.Cross => stage == 9 ? Own("lich_cross", "boss_cross") : "boss_cross",
                BossPatternType.Ring => stage == 5 ? Own("spore_burst", "boss_ring") : "boss_ring", // 5층 포자 구름(10-23)
                BossPatternType.RingInverse => stage == 5 ? Own("spore_burst", "boss_ring") : "boss_ring",
                BossPatternType.Snipe => "boss_snipe",
                BossPatternType.SnipeFollowUp => "boss_snipe",
                BossPatternType.Diagonal => "boss_diag",
                BossPatternType.Zigzag => "boss_diag",
                BossPatternType.Encircle => Own("ghost_volley", "boss_slam"),
                BossPatternType.TripleWave => "boss_slam",
                BossPatternType.MirrorShards => "morph",         // 거울 조각이 칸마다 터진다
                BossPatternType.AxeWave => Own("axe_wave", "boss_slam"),
                BossPatternType.Checker => Fx.Frames("lich_wave").Length > 0 ? "lich_wave" : "boss_ring", // 리치 전용 영혼불(10-19)
                BossPatternType.SoulOrbs => orbsDrawn ? null : "boss_ring",
                BossPatternType.Jump => Own("slime_splash", "boss_slam"),
                _ => null,
            };
            if (name != null)
                foreach (var t in tiles)
                    Fx.Play(name, new Vector3(t.x * GridConstants.CellSize, t.y * GridConstants.CellSize, 0f), 1.15f, fps: 16f, sortingOrder: 4);

            SfxPlayer.Play(Sfx.Slam);
            if (hitPlayer)
            {
                ActorJuice.Get(player).Flash(PlayerHurtTint);
                CameraShake.Shake(0.35f, 0.3f);
                SfxPlayer.Play(Sfx.Hurt);
            }
            else
            {
                CameraShake.Shake(0.12f, 0.18f);
            }
        }

        /// <summary>대시 직후(이미 새 칸으로 옮긴 뒤) - 지나온 길에 잔상을 남긴다. dashWave = 특성 "대시 파동"이 걸린 대시(고퀄이면 폭 3줄 전용 그림 하나로).</summary>
        public static void OnDash(PlayerActor player, Vector3 from, bool dashWave = false)
        {
            if (!Enabled)
                return;

            var to = player.GridWorldPosition;
            var renderer = player.GetComponent<SpriteRenderer>();
            if (renderer != null && (to - from).sqrMagnitude > 0.01f)
            {
                const int ghosts = 4;
                for (var i = 0; i < ghosts; i++)
                {
                    var pos = Vector3.Lerp(from, to, (float)i / ghosts);
                    var gc = WeaponTint;
                    DeathBurst.SpawnGhost(renderer.sprite, pos, player.transform.localScale.x, new Color(gc.r, gc.g, gc.b, 0.15f + 0.1f * i)); // 무기 등급 색(11-03 - 예전엔 늘 하늘색)
                }
            }
            var path = to - from;
            // 11-04 GPT 용사(HeroGpt)는 대쉬 그림(dash_*)이 있다 - 도착한 칸에서 돌진 모션 재생(없는 세트는 false로 그냥 넘어감)
            var dashAnim = player.GetComponent<SpriteAnimator>();
            if (dashAnim != null && path.sqrMagnitude > 0.01f)
                dashAnim.PlayDirClip("dash",
                    Mathf.Abs(path.x) >= Mathf.Abs(path.y) ? new Vector2Int(path.x > 0 ? 1 : -1, 0) : new Vector2Int(0, path.y > 0 ? 1 : -1),
                    HeroLook.DashClipSeconds);
            if (!(dashWave && PlayHqDashWave(from, to)))
                PlayDashStreak(from, to, 12f); // 11-03 분신·그림자 속도선과 같은 속도(22 → 12), 11-06 고퀄이면 hq_dash
            CameraShake.Shake(0.05f, 0.08f);
            SfxPlayer.Play(Sfx.Dash);
        }

        /// <summary>특성 "대시 파동"(11-03 사용자) - 대시하는 순간 양옆 줄에서 그림자 용사 둘이 튀어나와 본체와 나란히 돌진한다(피해 칸 폭 3줄이 보이게).
        /// from·to = 본체 출발·도착(세계 좌표), side = 옆 한 칸(세계 좌표 벡터). 그림은 지금 용사 몸 그림 + 무기 겹을 짙은 보라로.</summary>
        public static void OnDashWaveShadows(PlayerActor player, Vector3 from, Vector3 to, Vector3 side)
        {
            if (!Enabled || (to - from).sqrMagnitude < 0.01f)
                return;
            var body = player.GetComponent<SpriteRenderer>();
            if (body == null || body.sprite == null)
                return;
            Sprite weapon = null;
            var weaponTf = player.transform.Find("HeroWeapon");
            if (weaponTf != null && weaponTf.TryGetComponent<SpriteRenderer>(out var wr))
                weapon = wr.sprite;
            var hqWave = HqDashWaveFrames(from, to).Length > 0; // 11-06 고퀄 폭 3줄 그림(OnDash에서 이미 재생) - 그림자 줄 속도선은 따로 안 그림
            foreach (var s in new[] { side, -side })
            {
                var a = from + s;
                var b = to + s;
                DashShadowRunner.Spawn(body.sprite, weapon, body.flipX, player.transform.localScale.x, a, b,
                    DashShadowRunner.ShadowBody, DashShadowRunner.ShadowTrail, hqWave ? (System.Action)(() => { }) : () => PlayDashStreak(a, b, 12f));
            }
        }

        /// <summary>11-06 고퀄 "대시 파동" 전용 그림(hq_dash_wave_g{등급}_{1~4칸}) - 세로 3줄 폭 초승달 파동 + 세 줄 속도선. 고퀄이 아니거나 없으면 빈 배열.</summary>
        private static Sprite[] HqDashWaveFrames(Vector3 from, Vector3 to)
        {
            if (!HeroLook.IsHq)
                return System.Array.Empty<Sprite>();
            var cells = Mathf.Clamp(Mathf.RoundToInt((to - from).magnitude / GridConstants.CellSize), 1, 4);
            return Fx.Frames($"hq_dash_wave_g{HeroLook.WeaponGrade}_{cells}");
        }

        /// <summary>대시 파동 그림을 길 가운데에 길 방향으로(늘이지 않고 그대로). 그림이 없으면 false.</summary>
        private static bool PlayHqDashWave(Vector3 from, Vector3 to)
        {
            var frames = HqDashWaveFrames(from, to);
            var path = to - from;
            if (frames.Length == 0 || path.sqrMagnitude < 0.01f)
                return false;
            var cells = Mathf.Clamp(Mathf.RoundToInt(path.magnitude / GridConstants.CellSize), 1, 4);
            return Fx.Play($"hq_dash_wave_g{HeroLook.WeaponGrade}_{cells}", (from + to) * 0.5f, PlayerActor.PlayerSpriteScale * frames[0].rect.width / 64f,
                Mathf.Atan2(path.y, path.x) * Mathf.Rad2Deg, fps: 30f, sortingOrder: 2, speed: WaveSpeed(cells)) != null;
        }

        // ---- 12-01 사용자 "이대로 하자 고대는" - 고대(6) 대시 파동 "회오리 내파": 폭 3줄 범위의 살아남은 몹 그림을 길 가운데로 나선형으로 빨아들이고
        // (가운데 청록 회오리), 삼킨 채 번개 → 터지며 원래 칸으로 튕겨 낸다. 격자 위치·전투는 그대로, 그림만(ActorJuice.Vortex). 그림 = hq_vortex_g{등급}(바닥 겹)·
        // hq_vortex_bolt_g{등급}(번개), 50fps로 구움(예상도 mock_gather.py와 같은 타이밍). 그림이 있는 등급만. ----
        private const float VortexDelay = 0.10f, VortexPull = 0.55f, VortexHold = 0.30f, VortexOut = 0.30f;

        public static bool HasVortex => Enabled && HeroLook.IsHq && Fx.Frames($"hq_vortex_g{HeroLook.WeaponGrade}").Length > 0;

        public static void OnDashVortex(PlayerActor player, Vector3 center, IList<EnemyActor> mobs)
        {
            if (!HasVortex)
                return;
            var name = $"hq_vortex_g{HeroLook.WeaponGrade}";
            var bolt = $"hq_vortex_bolt_g{HeroLook.WeaponGrade}";
            var f = Fx.Frames(name);
            Fx.Play(name, center, PlayerActor.PlayerSpriteScale * f[0].rect.width / 64f, 0f, fps: 50f, sortingOrder: -5, delay: VortexDelay); // 바닥 위, 몹 아래
            var b = Fx.Frames(bolt);
            if (b.Length > 0)
                Fx.Play(bolt, center, PlayerActor.PlayerSpriteScale * b[0].rect.width / 64f, 0f, fps: 50f, sortingOrder: 8, delay: VortexDelay + VortexPull + 0.02f);
            for (var i = 0; i < mobs.Count; i++)
                if (mobs[i] != null && !mobs[i].Stats.IsDead)
                    ActorJuice.Get(mobs[i]).Vortex(center, VortexDelay + i * 0.025f, VortexPull, VortexHold, VortexOut, i % 2 == 0 ? 1f : -1f);
            player.StartCoroutine(VortexCues());
        }

        private static IEnumerator VortexCues()
        {
            yield return new WaitForSeconds(VortexDelay + VortexPull + 0.02f);
            ScreenFlash.Play(new Color(0.86f, 1f, 0.98f), 0.45f, 0.08f); // 번개 - 번쩍 두 번 + 흔들림
            CameraShake.Shake(0.06f, VortexHold);
            yield return new WaitForSeconds(0.12f);
            ScreenFlash.Play(new Color(0.86f, 1f, 0.98f), 0.35f, 0.06f);
            yield return new WaitForSeconds(VortexHold - 0.14f);
            CameraShake.Shake(0.14f, 0.14f); // 터지며 튕겨 냄
        }

        // ---- 12-01 사용자 "2.4초 걸리는 거 한 마리씩 잡아먹는" - 고대(6) 십자 회전 베기 "금빛 뱀": 청록 뱀이 솟아 용사를 감아 돌다 금빛으로 변해 고개를 쳐들고
        // (hq_snake_g{등급}), 베기에 살아남은 몹을 위부터 시계 방향으로 한 마리씩 물어 삼킨 뒤(칸 방향별 hq_snake_bite_g{등급}_XY, X·Y = 칸 + 2), 발밑으로 파고들어
        // (hq_snake_dive_g{등급}) 흙 충격파와 함께 산 몹을 원래 칸으로 뱉어 낸다. 베기에 죽은 몹은 안 삼킴(사용자 "죽으면 다시 뱉지는 말자").
        // 격자 위치·전투는 그대로, 그림만(ActorJuice.Swallow). 예상도 mock_swallow.py, 굽기 bake_snake.py. 회전 그림 0.6초 제한은 안 받는다(전체 약 1.5~2.4초). ----
        private const float SnakeIntroFps = 40f, SnakeBiteFps = 30f, SnakeDiveFps = 20f, SnakeBiteMaxTotal = 1.2f, SnakeSpitSeconds = 0.35f;
        private static bool _snakePending;
        private static float _snakeStart, _snakeBusyUntil;

        private static bool HasSnake => HeroLook.IsHq && Fx.Frames($"hq_snake_g{HeroLook.WeaponGrade}").Length > 0;

        private static float FxCells(Sprite[] frames) => PlayerActor.PlayerSpriteScale * frames[0].rect.width / 64f;

        /// <summary>뱀 등장(OnSpin에서). 뱀이 아직 나와 있으면(삼연 회전 등) null - 예전 십자 그림으로.</summary>
        private static Fx PlaySnakeIntro(PlayerActor player)
        {
            if (!HasSnake || Time.time < _snakeBusyUntil)
                return null;
            var name = $"hq_snake_g{HeroLook.WeaponGrade}";
            var f = Fx.Frames(name);
            var fx = Fx.Play(name, player.transform.position, FxCells(f), 0f, fps: SnakeIntroFps, sortingOrder: 7);
            if (fx == null)
                return null;
            _snakePending = true;
            _snakeStart = Time.time;
            _snakeBusyUntil = Time.time + f.Length / SnakeIntroFps + 0.5f; // OnSpinSnake가 끝까지 늘림
            return fx;
        }

        /// <summary>회전 베기 타격 뒤(PlayerActor.SpinStrikes) - 이번 회전이 뱀을 불렀으면 살아남은 몹을 차례로 삼키고 파고들어 뱉어 낸다.</summary>
        public static void OnSpinSnake(PlayerActor player, List<(EnemyActor Enemy, Vector2Int Offset)> targets)
        {
            if (!_snakePending)
                return;
            _snakePending = false;
            if (Time.time - _snakeStart > 0.2f)
                return;
            var g = HeroLook.WeaponGrade;
            var center = player.transform.position;
            var eat = new List<(EnemyActor Enemy, Vector2Int Offset, float Angle)>();
            foreach (var (e, o) in targets)
                if (e != null && !e.Stats.IsDead && Fx.Frames($"hq_snake_bite_g{g}_{o.x + 2}{o.y + 2}").Length > 0)
                    eat.Add((e, o, Mathf.Repeat(Mathf.Atan2(o.x, o.y), 2f * Mathf.PI)));
            eat.Sort((a, b) => a.Angle.CompareTo(b.Angle)); // 위부터 시계 방향
            var intro = Fx.Frames($"hq_snake_g{g}").Length / SnakeIntroFps;
            var biteFps = Mathf.Max(SnakeBiteFps, eat.Count * 5f / SnakeBiteMaxTotal); // 많으면 빨리 물어서 전체 길이를 묶음
            var biteTime = 5f / biteFps;
            var cell = GridConstants.CellSize;
            var diveAt = intro + eat.Count * biteTime;
            var spitAt = diveAt + 3f / SnakeDiveFps; // 파고들기 3장째 흙 충격파
            for (var i = 0; i < eat.Count; i++)
            {
                var o = eat[i].Offset;
                var name = $"hq_snake_bite_g{g}_{o.x + 2}{o.y + 2}";
                Fx.Play(name, center, FxCells(Fx.Frames(name)), 0f, fps: biteFps, sortingOrder: 7, delay: intro + i * biteTime);
                var mouth = center + new Vector3(o.x, o.y, 0f) * cell * 0.9f; // 그림의 물기 끝(칸 × 0.9)
                ActorJuice.Get(eat[i].Enemy).Swallow(mouth, intro + i * biteTime, biteTime * 0.4f, spitAt + i * 0.05f, center, SnakeSpitSeconds, i % 2 == 0 ? 1f : -1f);
            }
            var dive = $"hq_snake_dive_g{g}";
            var df = Fx.Frames(dive);
            if (df.Length > 0)
                Fx.Play(dive, center, FxCells(df), 0f, fps: SnakeDiveFps, sortingOrder: 7, delay: diveAt);
            _snakeBusyUntil = Time.time + diveAt + df.Length / SnakeDiveFps;
            player.StartCoroutine(SnakeCues(intro, eat.Count, biteTime, spitAt));
        }

        private static IEnumerator SnakeCues(float intro, int count, float biteTime, float spitAt)
        {
            var t0 = Time.time;
            yield return new WaitForSeconds(10f / SnakeIntroFps);
            ScreenFlash.Play(new Color(1f, 0.88f, 0.45f), 0.3f, 0.08f); // 금빛으로 변함
            for (var i = 0; i < count; i++)
            {
                var wait = intro + (i + 0.4f) * biteTime - (Time.time - t0); // 무는 순간
                if (wait > 0f)
                    yield return new WaitForSeconds(wait);
                CameraShake.Shake(0.05f, 0.08f);
            }
            var w = spitAt - (Time.time - t0);
            if (w > 0f)
                yield return new WaitForSeconds(w);
            CameraShake.Shake(0.14f, 0.16f); // 파고들며 뱉어 냄
        }

        /// <summary>11-09 사용자 "이펙트가 긴 스킬들 시간 줄이자" - 고퀄 베기·대시·파동 그림 최대 길이(초), 회전 베기는 따로. 넘으면 그만큼 빠르게 튼다.</summary>
        private const float HqSkillMaxSeconds = 0.45f;
        private const float HqSpinMaxSeconds = 0.6f;

        /// <summary>대시 파동 그림 배속 - 발톱·바닥 문장도 이 값으로 같이 빨라져야 파동과 맞물린다.</summary>
        private static float WaveSpeed(int cells) => Fx.Speed($"hq_dash_wave_g{HeroLook.WeaponGrade}_{Mathf.Clamp(cells, 1, 4)}", 30f, HqSkillMaxSeconds);

        /// <summary>11-07 고퀄 "대시 파동" - 폭 3줄 범위 안 몹 위에 붉은 발톱(hq_wave_claw_g{등급}). 앞발이 흩어지며 그 칸 발톱 자국이 드러나는 때에 맞춰 늦게 뜬다.
        /// step = 출발 다음 칸부터 몇 번째 칸(1~), cells = 대시 칸 수. 그림이 없는 등급은 그냥 넘어감.</summary>
        public static void OnDashWaveClaw(Vector3 position, int step, int cells, float angle, int side = 0)
        {
            if (!Enabled || !HeroLook.IsHq)
                return;
            var name = $"hq_wave_claw_g{HeroLook.WeaponGrade}";
            var frames = Fx.Frames(name);
            if (frames.Length == 0)
                return;
            cells = Mathf.Clamp(cells, 1, 4);
            var delay = HasWaveTile ? WaveTileDelay(step, side, cells) // 바닥 칸 그림이 있는 등급(신화~) = 그 칸에 불붙는 때
                : (cells + 3 + 2.5f * (step - 0.5f) / cells) / 30f; // 대시 파동 그림(30fps)에서 자국이 드러나는 장
            Fx.Play(name, position, PlayerActor.PlayerSpriteScale * frames[0].rect.width / 64f, angle, fps: 30f, sortingOrder: 6, delay: delay, speed: WaveSpeed(cells));
        }

        private static bool HasWaveTile => HeroLook.IsHq && Fx.Frames($"hq_wave_tile_g{HeroLook.WeaponGrade}").Length > 0;

        /// <summary>대시 파동 바닥 칸에 불이 붙는 때(초) - 용이 다 지나간 뒤(칸 수 + 5장) 범위 한가운데부터 바깥으로 4장에 걸쳐 번짐(30fps).
        /// step = 출발 다음 칸부터 1~, side = 옆줄(-1·0·1). 그림 쪽 skill_myth.wave_tile·dash_wave와 같은 셈.</summary>
        private static float WaveTileDelay(int step, int side, int cells)
        {
            const float px = 51.2f; // 그림의 한 칸
            var dx = (step - (cells + 1) * 0.5f) * px / (cells * px * 0.5f + 6f);
            var dy = side * px / (1.5f * px + 4f);
            return (cells + 5 + 4f * Mathf.Min(1f, Mathf.Sqrt(dx * dx + dy * dy))) / 30f;
        }

        /// <summary>11-07 고퀄 "대시 파동" 바닥 한 칸(hq_wave_tile_g{등급} - 칸마다 불 문장 + 불꽃). 벽 칸은 부르는 쪽(PlayerActor)이 뺀다(사용자 "바닥에만 문양").
        /// 위에서 본 문장이라 돌리지 않음. 그림이 없는 등급은 그냥 넘어감.</summary>
        public static void OnDashWaveTile(Vector3 position, int step, int side, int cells)
        {
            if (!Enabled || !HasWaveTile)
                return;
            var name = $"hq_wave_tile_g{HeroLook.WeaponGrade}";
            var frames = Fx.Frames(name);
            cells = Mathf.Clamp(cells, 1, 4);
            Fx.Play(name, position, PlayerActor.PlayerSpriteScale * frames[0].rect.width / 64f, 0f, fps: 30f, sortingOrder: -5, delay: WaveTileDelay(step, side, cells), speed: WaveSpeed(cells)); // 바닥(-10)·벽(-8) 위, 몹·용사(0~1) 아래
        }

        /// <summary>특성 "분신 대시" - 분신이 지나간 길(from → to)에 플레이어 잔상과 대시 궤적. 소리·흔들림은 본체 대시가 낸다.</summary>
        public static void OnDashClone(PlayerActor player, Vector3 from, Vector3 to)
        {
            if (!Enabled)
                return;

            var renderer = player.GetComponent<SpriteRenderer>();
            if (renderer != null && renderer.sprite != null && (to - from).sqrMagnitude > 0.01f)
            {
                // 11-03 사용자 "분신도 대시 이펙트" - 멈춰 있던 잔상 4개 대신, 푸른 분신(몸 + 무기 겹)이 대각선으로 달려 나가며 잔상을 남긴다
                Sprite weapon = null;
                var weaponTf = player.transform.Find("HeroWeapon");
                if (weaponTf != null && weaponTf.TryGetComponent<SpriteRenderer>(out var wr))
                    weapon = wr.sprite;
                DashShadowRunner.Spawn(renderer.sprite, weapon, renderer.flipX, player.transform.localScale.x, from, to,
                    DashShadowRunner.CloneBody, DashShadowRunner.CloneTrail, () => { });
            }
            PlayDashStreak(from, to, 12f); // 11-07 사용자 "동시에 3개" - 분신이 도착한 뒤가 아니라 본체 대시와 같이 바로
        }

        /// <summary>대시 속도선(무기 등급 그림) - from → to 길 위에.</summary>
        private static void PlayDashStreak(Vector3 from, Vector3 to, float fps)
        {
            var path = to - from;
            if (path.sqrMagnitude > 0.01f)
            {
                var size = path.magnitude / GridConstants.CellSize + 0.6f;
                var angle = Mathf.Atan2(path.y, path.x) * Mathf.Rad2Deg;
                // 11-07 고퀄 대각선 길(분신 대시) - 대각선 전용 그림(hq_dash_diag_g{등급}_{대각 1~4칸}, 오른쪽 위로 그림)을 (각도 - 45)로 = 90도 단위라 픽셀이 안 깨짐
                if (HeroLook.IsHq && Mathf.Abs(Mathf.Abs(path.x) - Mathf.Abs(path.y)) < GridConstants.CellSize * 0.1f)
                {
                    var diagCells = Mathf.Clamp(Mathf.RoundToInt(Mathf.Abs(path.x) / GridConstants.CellSize), 1, 4);
                    var diagName = $"hq_dash_diag_g{HeroLook.WeaponGrade}_{diagCells}";
                    var diag = Fx.Frames(diagName);
                    if (diag.Length > 0 && Fx.Play(diagName, (from + to) * 0.5f, PlayerActor.PlayerSpriteScale * diag[0].rect.width / 64f, angle - 45f, fps: 30f, sortingOrder: 2, speed: Fx.Speed(diagName, 30f, HqSkillMaxSeconds)) != null)
                        return;
                }
                // 고퀄: 대시 거리별 그림(hq_dash_g{등급}_{1~4칸}, 11-06 - 늘이면 앞발·픽셀 크기가 달라져서 칸 수마다 따로 그림), 늘이지 않고 그대로
                var cells = Mathf.Clamp(Mathf.RoundToInt(path.magnitude / GridConstants.CellSize), 1, 4);
                var hqName = $"dash_g{HeroLook.WeaponGrade}_{cells}";
                var hq = HeroLook.IsHq ? Fx.Frames("hq_" + hqName) : System.Array.Empty<Sprite>();
                if (hq.Length == 0 || Fx.Play("hq_" + hqName, (from + to) * 0.5f, PlayerActor.PlayerSpriteScale * hq[0].rect.width / 64f, angle, fps: 30f, sortingOrder: 2, speed: Fx.Speed("hq_" + hqName, 30f, HqSkillMaxSeconds)) == null)
                    PlayGraded("dash", (from + to) * 0.5f, size, angle, fps, 2);
            }
        }

        /// <summary>11-06 고퀄 그림체 전용 스킬 이펙트(Effects/hq_{name}_g{등급}, pixelfx 등급색, 30fps) - 고퀄이 아니거나 그림이 없으면 null.</summary>
        private static Fx PlayHqSkill(string name, Vector3 position, float size, float angle, int sortingOrder, string variant = "", float speed = 0f) =>
            HeroLook.IsHq && size > 0f ? Fx.Play($"hq_{name}_g{HeroLook.WeaponGrade}{variant}", position, size, angle, fps: 30f, sortingOrder: sortingOrder, speed: speed) : null;

        /// <summary>11-09 회전 베기 본 그림 배속(최대 HqSpinMaxSeconds) - 아래 겹도 같은 값으로.</summary>
        private static float HqSpinSpeed(string name, string variant = "") => Fx.Speed($"hq_{name}_g{HeroLook.WeaponGrade}{variant}", 30f, HqSpinMaxSeconds);

        /// <summary>11-11 영원 회전 베기 시계 - 이번 판에서 회전 베기를 쓴 횟수(1~12 순환). 판 시작(LoopManager)에서 0.</summary>
        private static int _spinClock;

        public static void ResetSpinClock() => _spinClock = 0;

        /// <summary>11-07 같은 스킬의 다른 버전 그림(hq_{name}_g{등급}_v1, _v2 ...)이 있으면 원본 포함 무작위 하나의 꼬리말("" = 원본).</summary>
        private static string HqVariant(string name)
        {
            var n = 1;
            while (n < 32 && Fx.Has($"hq_{name}_g{HeroLook.WeaponGrade}_v{n}")) // 12-01 초월 십자 20가지(원본 + _v1~_v19) - 예전 상한 8
                n++;
            var pick = Random.Range(0, n);
            return pick == 0 ? "" : $"_v{pick}";
        }

        /// <summary>고퀄 스킬 그림 크기(칸) - 그림 1px = 용사 그림 1px(용사 64px = PlayerSpriteScale칸). 그림이 없으면 0.</summary>
        private static float HqSkillCells(string name, string variant = "") // 12-03 버전 그림마다 크기가 달라 꼬리말까지 보고 잼
        {
            var frames = Fx.Frames($"hq_{name}_g{HeroLook.WeaponGrade}{variant}");
            return frames.Length > 0 ? PlayerActor.PlayerSpriteScale * frames[0].rect.width / 64f : 0f;
        }

        /// <summary>십자 문장 회오리 그림 크기(칸) - spin_cross_g 그림(160px)이 5.5칸 폭 기준으로 그려졌다(한 칸 ≈ 29px).</summary>
        private const float SpinCrossSize = 5.5f;

        /// <summary>대시 잔상·회전 파편 색 = 무기 등급 색(11-03 사용자 "하나로 통일") - 일반(흰색)은 예전 하늘색, 영원은 그 순간의 무지개 색.</summary>
        private static Color WeaponTint
        {
            get
            {
                var grade = (ItemGrade)HeroLook.WeaponGrade;
                return grade == ItemGrade.Common ? new Color(0.6f, 0.85f, 1f) : EquipmentData.GradeColor(grade);
            }
        }

        /// <summary>무기 등급별 스킬 이펙트(11-03 - Effects/{name}_g0~9, 무기 미장착 = 일반) - 그림이 없으면 예전 {name}.</summary>
        private static Fx PlayGraded(string name, Vector3 position, float size, float angle, float fps, int sortingOrder) =>
            Fx.Play($"{name}_g{HeroLook.WeaponGrade}", position, size, angle, fps: fps, sortingOrder: sortingOrder)
            ?? Fx.Play(name, position, size, angle, fps: fps, sortingOrder: sortingOrder);

        /// <summary>회전 베기 - 플레이어가 한 바퀴 돌고 주변으로 파편이 퍼진다(타격 연출은 몹마다 OnPlayerHitEnemy가 따로).</summary>
        public static void OnSpin(PlayerActor player, bool wide = false)
        {
            if (!Enabled)
                return;

            if (!HeroLook.PlaySpin(player.GetComponent<SpriteAnimator>())) // 11-03 회전 베기 전용 용사 스프라이트(돌아서며 휘두름) - 없으면 예전 그림 통째 회전
                ActorJuice.Get(player).Spin();
            // 주변 8칸을 감싸는 고리(끝없는 회전 5x5면 크게). 3층 보스 유물 "십자 문장"(가운데 3x3 + 상하좌우 끝 1칸)이면 그 모양대로 휘도는 전용 그림
            // spin_cross_g{등급}(11-03 사용자 - 안 베는 칸은 안 지나가게 그림, 160px = 5.5칸). 그림만, 공격 범위 PlayerActor.SpinOffsets는 그대로.
            Fx swirl = null;
            if (HeroLook.IsHq) // 11-06 고퀄: 위에서 본 회전 고리(반지름 약 1.2칸), 끝없는 회전 5x5면 5/3배. 십자 문장은 고리 + 상하좌우 2칸 속도선
            {
                if (!wide && Relics.Has(RelicType.CrossCrest))
                    swirl = PlaySnakeIntro(player); // 12-01 고대: 금빛 뱀(그림이 있는 등급만, 뱀이 이미 나와 있으면 아래 예전 그림)
                if (swirl == null && !wide && Relics.Has(RelicType.CrossCrest))
                {
                    // 11-07 Unknown: 블랙홀 폭발 모양이 매번 다르게(사용자 "자유분방하게") - 그림 hq_spin_cross_g{등급}, _v1, _v2 ... 중 무작위(위·아래 겹 같은 번호)
                    var v = HqVariant("spin_cross");
                    var crossSpeed = HqSpinSpeed("spin_cross", v);
                    swirl = PlayHqSkill("spin_cross", player.transform.position, HqSkillCells("spin_cross", v), 0f, 7, v, crossSpeed);
                    if (swirl != null) // 용사 아래 겹(있는 등급만 - Unknown 마름모 블랙홀)
                        PlayHqSkill("spin_cross_under", player.transform.position, HqSkillCells("spin_cross_under", v), 0f, -5, v, crossSpeed);
                }
                if (swirl == null)
                {
                    // 11-11 영원 "시계탑 정오": 회전 베기 쓸 때마다 시침이 한 칸(1번째 = 1시 ... 12번째 = 12시, 다시 1시) - 그림 hq_spin_g{등급}_h1~h11, 12시 = 원본
                    _spinClock = _spinClock % 12 + 1;
                    var hv = _spinClock < 12 && Fx.Has($"hq_spin_g{HeroLook.WeaponGrade}_h{_spinClock}") ? $"_h{_spinClock}" : "";
                    if (hv == "" && !Fx.Has($"hq_spin_g{HeroLook.WeaponGrade}_h1"))
                        hv = HqVariant("spin"); // 12-03 초월: 이중 차원 베기·은하 소용돌이·공간 메아리(hq_spin_g7, _v1, _v2) 중 무작위
                    var spinSpeed = HqSpinSpeed("spin", hv);
                    swirl = PlayHqSkill("spin", player.transform.position, HqSkillCells("spin", hv) * (wide ? 5f / 3f : 1f), 0f, 7, hv, spinSpeed);
                    // 11-07 용사 아래 겹(hq_spin_under_g{등급}, 있는 등급만 - Unknown 블랙홀 본체·원반 뒤쪽): 용사를 가리지 않게 바닥(-10)·벽(-8) 위, 몹·용사(0~1) 아래
                    if (swirl != null)
                        PlayHqSkill("spin_under", player.transform.position, HqSkillCells("spin_under") * (wide ? 5f / 3f : 1f), 0f, -5, "", spinSpeed);
                }
            }
            if (swirl == null && !wide && Relics.Has(RelicType.CrossCrest))
                swirl = Fx.Play($"spin_cross_g{HeroLook.WeaponGrade}", player.transform.position, SpinCrossSize, fps: 22f, sortingOrder: 7);
            if (swirl == null)
                swirl = PlayGraded("spin", player.transform.position, wide ? 5.5f : 3.3f, 0f, 22f, 7);
            DeathBurst.Spawn(player.transform.position, WeaponTint, count: swirl != null ? 8 : 16, speed: 7f, size: 0.12f); // 파편도 무기 등급 색(11-03 - 예전엔 늘 하늘색)
            CameraShake.Shake(0.1f, 0.12f);
            SfxPlayer.Play(Sfx.Spin);
        }

        /// <summary>보스가 예고 칸을 깔 때 - 짧은 경고음. 패턴 전용 효과음 파일(Resources/Sounds/Telegraph/패턴 이름, 예: Charge)이 있으면 그걸로(10-23 - 파일만 넣으면 된다).</summary>
        public static void OnTelegraph(BossPatternType? pattern = null)
        {
            if (!Enabled)
                return;

            if (pattern.HasValue && SfxPlayer.PlayFile($"Sounds/Telegraph/{pattern.Value}"))
                return;
            SfxPlayer.Play(Sfx.Warning);
        }

        /// <summary>크게 회복했을 때(방 클리어 회복, 회복 샘) - 초록 십자가 떠오른다.</summary>
        public static void OnHeal(PlayerActor player)
        {
            if (!Enabled)
                return;
            Fx.Play("heal", player.transform.position, 1.3f, fps: 14f, sortingOrder: 8);
        }

        /// <summary>특성 "노다지" - 화면이 금빛으로 살짝 반짝이고 금화가 비처럼 쏟아진다(CoinRain).</summary>
        public static void OnBonanza(PlayerActor player)
        {
            if (!Enabled)
                return;
            ScreenFlash.Play(new Color(1f, 0.88f, 0.45f), 0.35f, 0.3f);
            CoinRain.Play(player.transform.position);
            SfxPlayer.Play(Sfx.ChestOpen);
        }

        /// <summary>퍼즐·미니게임·도전 성공(보너스 카드) - 화면이 금빛으로 반짝이고, 발밑에서 별빛 빛줄기가 퍼지며 금가루가 터진다.
        /// 레벨업 기둥(OnLevelUp)은 진짜 레벨이 오를 때만 - 보너스 카드인데 레벨업처럼 보여 헷갈렸다(사용자 지적).</summary>
        public static void OnBonusReward(PlayerActor player)
        {
            if (!Enabled)
                return;
            var pos = player.transform.position;
            ScreenFlash.Play(new Color(1f, 0.88f, 0.45f), 0.45f, 0.35f); // 화면 전체가 금빛으로 한 번 반짝
            Fx.Play("success", pos, 3.2f, fps: 18f, sortingOrder: 9);    // 별빛 빛줄기 + 퍼지는 고리(3칸 크기)
            CameraShake.Shake(0.06f, 0.12f);
            ActorJuice.Get(player).Flash(new Color(1f, 0.9f, 0.45f));
            DeathBurst.Spawn(pos, new Color(1f, 0.82f, 0.25f), count: 30, speed: 6f, size: 0.16f);
            DeathBurst.Spawn(pos, new Color(1f, 1f, 0.85f), count: 14, speed: 9f, size: 0.09f);
            Fx.Play("coin", pos + Vector3.up * GridConstants.CellSize * 0.5f, 0.5f, fps: 14f, sortingOrder: 10, riseCells: 1.1f);
        }

        /// <summary>레벨업 - 발밑에서 금빛 기둥이 솟는다.</summary>
        public static void OnLevelUp(PlayerActor player)
        {
            if (!Enabled)
                return;
            // 그림이 세로로 길어서(48x96) 아래쪽 고리가 발밑에 오게 위로 올린다.
            Fx.Play("levelup", player.transform.position + Vector3.up * GridConstants.CellSize * 0.95f, 1.3f, fps: 14f, sortingOrder: 8);
        }

        /// <summary>골드를 얻은 자리 - 동전이 돌며 떠오른다.</summary>
        public static void OnGold(Vector3 position)
        {
            if (!Enabled)
                return;
            Fx.Play("coin", position + Vector3.up * GridConstants.CellSize * 0.3f, 0.4f, fps: 14f, sortingOrder: 8, riseCells: 0.9f);
        }

        /// <summary>보스가 졸개를 부른 칸 - 붉은 마법진.</summary>
        public static void OnSummon(Vector3 position)
        {
            if (!Enabled)
                return;
            Fx.Play("summon", position, 1.5f, fps: 14f, sortingOrder: 2);
        }

        /// <summary>거울 깨기 - 크게 흔들리며 거울 조각이 더 크게 터진다.</summary>
        public static void OnMirrorBroken(EnemyActor boss)
        {
            if (!Enabled)
                return;
            Fx.Play("morph", boss.transform.position, 4.2f, fps: 14f, sortingOrder: 8);
            CameraShake.Shake(0.25f, 0.3f);
            SfxPlayer.Play(Sfx.Crit);
        }

        /// <summary>거울 가면 기사가 다른 보스로 변신 - 거울 조각이 모여 거울판이 서고 깨져 흩어진다(knight_morph, 10-19). 없으면 예전 조각 터짐.</summary>
        public static void OnMorph(EnemyActor boss)
        {
            if (!Enabled)
                return;
            if (Fx.Play("knight_morph", boss.transform.position, 3.6f, fps: 40f, sortingOrder: 8) == null)
                Fx.Play("morph", boss.transform.position, 3.2f, fps: 16f, sortingOrder: 8);
            CameraShake.Shake(0.08f, 0.15f);
        }

        /// <summary>아이템을 쓴 순간 - 설치형은 놓은 칸에 먼지, 범위형은 그 범위만큼 퍼지는 그림, 몸에 거는 건 색 고리.
        /// (보호막·반사 부적·약점 표식·기절은 그 뒤로 StatusIcons가 계속 보여준다.)</summary>
        public static void OnItemUsed(PlayerActor player, ItemType type, Vector2Int target)
        {
            if (!Enabled)
                return;
            var cell = GridConstants.CellSize;
            var at = player.transform.position;
            var targetPos = new Vector3(target.x * cell, target.y * cell, 0f);
            switch (type)
            {
                case ItemType.Torch:
                case ItemType.Trap:
                case ItemType.Decoy:
                case ItemType.Bomb:
                    Fx.Play("item_place", targetPos, 0.9f, fps: 14f, sortingOrder: 3);
                    break;
                case ItemType.Smoke:
                    Fx.Play("item_smoke", at, ItemInfo.SmokeRadius * 2 + 1.5f, fps: 10f, sortingOrder: 8);
                    break;
                case ItemType.Flash:
                    Fx.Play("item_flash", at, ItemInfo.FlashRadius * 2 + 2f, fps: 14f, sortingOrder: 8);
                    CameraShake.Shake(0.08f, 0.12f);
                    break;
                case ItemType.Cleanse:
                    Fx.Play("item_cleanse", at, 1.3f, fps: 14f, sortingOrder: 8);
                    break;
                case ItemType.Reflect:
                    Fx.Play("item_ring", at, 1.8f, tint: new Color(1f, 0.85f, 0.35f), fps: 14f, sortingOrder: 8);
                    break;
                case ItemType.Weakness:
                    Fx.Play("item_ring", at, ItemInfo.WeaknessRadius * 2 + 1f, tint: new Color(1f, 0.35f, 0.35f), fps: 12f, sortingOrder: 8);
                    break;
                case ItemType.Barrier:
                    Fx.Play("item_ring", at, 1.6f, tint: new Color(0.55f, 0.85f, 1f), fps: 14f, sortingOrder: 8);
                    break;
            }
        }
    }

    /// <summary>화면 전체를 한 색으로 잠깐 덮었다가 사라지게(성공 반짝임 등). 맨 위 캔버스 하나를 처음 쓸 때 만들어 두고 다시 쓴다.
    /// 실제 시간 기준(Time.unscaledDeltaTime)이라 멈춤과 상관없이 사라진다. 봇 중엔 아무것도 안 한다.</summary>
    public class ScreenFlash : MonoBehaviour
    {
        private static ScreenFlash _instance;
        private UnityEngine.UI.Image _image;
        private Color _color;
        private float _peak, _duration, _time;

        public static void Play(Color color, float peakAlpha, float duration)
        {
            if (DamagePopup.Suppressed)
                return;
            if (_instance == null)
            {
                var go = new GameObject("ScreenFlash", typeof(RectTransform));
                var canvas = go.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 45; // 퍼즐 안내(40) 위, 대화창(50)·Esc 메뉴(100) 아래
                _instance = go.AddComponent<ScreenFlash>();
                var imageGo = new GameObject("Flash", typeof(RectTransform));
                imageGo.transform.SetParent(go.transform, false);
                var rect = (RectTransform)imageGo.transform;
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = rect.offsetMax = Vector2.zero;
                _instance._image = imageGo.AddComponent<UnityEngine.UI.Image>();
                _instance._image.raycastTarget = false; // 클릭·터치는 그대로 아래로
            }
            _instance._color = color;
            _instance._peak = peakAlpha;
            _instance._duration = Mathf.Max(0.01f, duration);
            _instance._time = 0f;
            _instance.enabled = true;
            _instance._image.enabled = true;
            _instance.Apply();
        }

        private void Apply()
        {
            var t = Mathf.Clamp01(_time / _duration);
            // 아주 짧게 확 밝아졌다가(앞 15%) 부드럽게 사라진다
            var a = t < 0.15f ? _peak * (t / 0.15f) : _peak * (1f - (t - 0.15f) / 0.85f) * (1f - (t - 0.15f) / 0.85f);
            _image.color = new Color(_color.r, _color.g, _color.b, a);
        }

        private void Update()
        {
            _time += Time.unscaledDeltaTime;
            Apply();
            if (_time >= _duration)
            {
                _image.enabled = false;
                enabled = false;
            }
        }
    }

    /// <summary>대시 파동 그림자 용사 - from에서 튀어나와(작게 → 크게) to까지 짧게 돌진하고, 지나는 길에 잔상을 남긴 뒤 흐려진다.</summary>
    public class DashShadowRunner : MonoBehaviour
    {
        private const float PopSeconds = 0.05f;
        private const float RunSeconds = 0.16f;
        private const float FadeSeconds = 0.22f;
        public static readonly Color ShadowBody = new Color(0.22f, 0.12f, 0.42f, 0.9f);   // 대시 파동 그림자(짙은 보라)
        public static readonly Color ShadowTrail = new Color(0.4f, 0.25f, 0.8f, 0.55f);
        public static readonly Color CloneBody = new Color(0.6f, 0.85f, 1f, 0.7f);        // 분신 대시 분신(푸른빛 반투명)
        public static readonly Color CloneTrail = new Color(0.45f, 0.75f, 1f, 0.6f); // 11-03 "분신 잔상이 안 보인다" - 0.3은 바닥에서 거의 안 보였다
        private Color Body = ShadowBody;
        private Color Trail = ShadowTrail;

        private SpriteRenderer _body;
        private SpriteRenderer _weapon;
        private Vector3 _from, _to;
        private float _size, _start, _lastGhost;
        private Sprite _sprite;
        private System.Action _onRun; // 달리기 시작하는 순간 한 번(분신 대시 속도선)

        public static void Spawn(Sprite body, Sprite weapon, bool flipX, float size, Vector3 from, Vector3 to) =>
            Spawn(body, weapon, flipX, size, from, to, ShadowBody, ShadowTrail);

        public static void Spawn(Sprite body, Sprite weapon, bool flipX, float size, Vector3 from, Vector3 to, Color bodyColor, Color trailColor,
            System.Action onRun = null)
        {
            var go = new GameObject("DashShadow");
            var runner = go.AddComponent<DashShadowRunner>();
            runner.Body = bodyColor;
            runner.Trail = trailColor;
            runner._onRun = onRun;
            runner._body = VisualUtil.CreateSpriteVisual(go, body, size, sortingOrder: 1);
            runner._body.flipX = flipX;
            runner._body.color = bodyColor;
            RoomClip.Apply(runner._body);
            if (weapon != null)
            {
                var w = new GameObject("Weapon");
                w.transform.SetParent(go.transform, false);
                runner._weapon = w.AddComponent<SpriteRenderer>();
                runner._weapon.sprite = weapon;
                runner._weapon.flipX = flipX;
                runner._weapon.sortingOrder = 1;
                runner._weapon.color = bodyColor;
                RoomClip.Apply(runner._weapon);
            }
            runner._sprite = body;
            runner._from = from;
            runner._to = to;
            runner._size = size;
            runner._start = Time.time;
            go.transform.position = from + new Vector3(0f, 0f, 0.05f);
            go.transform.localScale = new Vector3(size * 0.6f, size * 0.6f, 1f);
        }

        private void Update()
        {
            var t = Time.time - _start;
            if (t < PopSeconds) // 튀어나옴 - 작게 → 제 크기
            {
                var k = t / PopSeconds;
                transform.localScale = new Vector3(_size * Mathf.Lerp(0.6f, 1.1f, k), _size * Mathf.Lerp(0.6f, 1.1f, k), 1f);
                return;
            }
            t -= PopSeconds;
            if (_onRun != null)
            {
                var onRun = _onRun;
                _onRun = null;
                onRun();
            }
            if (t < RunSeconds) // 돌진
            {
                var k = 1f - (1f - t / RunSeconds) * (1f - t / RunSeconds); // 빨리 나가서 감속
                transform.position = Vector3.Lerp(_from, _to, k) + new Vector3(0f, 0f, 0.05f);
                transform.localScale = new Vector3(_size, _size, 1f); // 잔상은 안 남긴다(11-03 사용자) - 지나간 길엔 무기 등급 대시 속도선(onRun)
                return;
            }
            t -= RunSeconds;
            if (t < FadeSeconds) // 흐려짐
            {
                var a = Body.a * (1f - t / FadeSeconds);
                var c = new Color(Body.r, Body.g, Body.b, a);
                _body.color = c;
                if (_weapon != null)
                    _weapon.color = c;
                return;
            }
            Destroy(gameObject);
        }
    }
}
