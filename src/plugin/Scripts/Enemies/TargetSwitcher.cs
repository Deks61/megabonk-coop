using Assets.Scripts.Actors.Enemies;
using OmniBonk.Helpers;
using OmniBonk.Services;
using Microsoft.Extensions.DependencyInjection;
using MonoMod.Utils;
using UnityEngine;

namespace OmniBonk.Scripts.Enemies
{
    public class TargetSwitcher : MonoBehaviour
    {
        private Enemy enemy;
        private float timer = 0f;
        private float delay = 0f;
        private float switchMaxDistance = 100f;
        private (Transform transform, Rigidbody rigidBody) currentTarget = (null, null);

        private uint currentTargetNetplayId = 0;
        private (float min, float max) switchIntervalRange = (2f, 6f);
        private IPlayerManagerService playerManagerService;
        private ISynchronizationService synchronizationService;
        private DynamicData enemyData;
        // PERF 1C: cached; `enemy.transform` is an interop call. Refreshed wherever `enemy` changes.
        private Transform enemyTransform;

        private void Awake()
        {
            playerManagerService = Plugin.Services.GetService<IPlayerManagerService>();
            synchronizationService = Plugin.Services.GetService<ISynchronizationService>();
        }

        public uint StartSwitching(Enemy targetEnemy, bool pickACloseTarget = false)
        {
            enemy = targetEnemy;
            enemyData = DynamicData.For(enemy);
            enemyTransform = targetEnemy.transform;
            currentTarget = (null, null);
            currentTargetNetplayId = 0;
            ResetTimer();

            // PERF 1A: also registered here in case Il2CppInterop never fires OnEnable (unverified). Idempotent.
            TargetSwitcherManager.Register(this);

            if (pickACloseTarget)
            {
                PickACloseTarget();
            }
            else
            {
                PickANewTarget();
            }

            if (currentTarget.rigidBody != null)
            {
                enemyData.Set("targetId", currentTargetNetplayId);
                enemy.target = currentTarget.rigidBody;
            }

            return currentTargetNetplayId;
        }

        public void UpdateSwitchIntervalRange(float minSeconds, float maxSeconds)
        {
            switchIntervalRange = (minSeconds, maxSeconds);
        }

        public void UpdateSwitchMaxDistance(float distance)
        {
            switchMaxDistance = distance;
        }

        private bool IsPlayerStealthed(uint connectionId)
            => RewardStealthHelper.IsPlayerStealthed(connectionId, playerManagerService);

        internal void SyncTarget(uint newTargetId, Rigidbody newTargetRb)
        {
            currentTargetNetplayId = newTargetId;
            currentTarget = (newTargetRb != null ? newTargetRb.transform : null, newTargetRb);
        }

        private void PickANewTarget()
        {
            // FIX P1-4: shared buffer, no allocation. Safe: main thread, nothing below re-enters it.
            var alives = playerManagerService.GetAllPlayersAliveNonAlloc();
            if (alives.Count == 0) return;

            int nonStealthedCount = 0;
            for (int i = 0; i < alives.Count; i++)
            {
                if (!IsPlayerStealthed(alives[i].ConnectionId))
                {
                    nonStealthedCount++;
                }
            }

            OmniBonk.Common.Models.Player selectedPlayer = null;
            if (nonStealthedCount > 0)
            {
                int targetOrdinal = Random.Range(0, nonStealthedCount);
                int ordinal = 0;
                for (int i = 0; i < alives.Count; i++)
                {
                    if (IsPlayerStealthed(alives[i].ConnectionId))
                    {
                        continue;
                    }

                    if (ordinal == targetOrdinal)
                    {
                        selectedPlayer = alives[i];
                        break;
                    }

                    ordinal++;
                }
            }

            selectedPlayer ??= alives[Random.Range(0, alives.Count)];

            if (playerManagerService.IsRemoteConnectionId(selectedPlayer.ConnectionId))
            {
                // Alive does not imply spawned (e.g. mid-disconnect).
                var netplayer = playerManagerService.GetNetPlayerByNetplayId(selectedPlayer.ConnectionId);
                if (netplayer == null || netplayer.Model == null)
                {
                    return; // keep the existing target rather than clearing it
                }

                currentTarget = (netplayer.Model.transform, netplayer.Rigidbody);
            }
            else
            {
                currentTarget = (GameManager.Instance.player.transform, GameManager.Instance.player.playerMovement.rb);
            }

            currentTargetNetplayId = selectedPlayer.ConnectionId;
        }

        private void PickACloseTarget()
        {
            // FIX P1-4: as above.
            var alives = playerManagerService.GetAllPlayersAliveNonAlloc();
            if (alives.Count == 0) return;

            if (enemyTransform == null)
            {
                return;
            }

            bool hasVisiblePlayer = false;
            for (int i = 0; i < alives.Count; i++)
            {
                if (!IsPlayerStealthed(alives[i].ConnectionId))
                {
                    hasVisiblePlayer = true;
                    break;
                }
            }

            // PERF 1C: one native position read; squared distances.
            var enemyPosition = enemyTransform.position;

            var closestSqrDistance = float.MaxValue;
            (Transform transform, Rigidbody rigidBody) closestTarget = (null, null);

            uint closestNetplayId = 0;
            foreach (var player in alives)
            {
                if (hasVisiblePlayer && IsPlayerStealthed(player.ConnectionId))
                {
                    continue;
                }

                (Transform transform, Rigidbody rigidBody) target;
                if (playerManagerService.IsRemoteConnectionId(player.ConnectionId))
                {
                    // Same guard as PickANewTarget: alive does not imply spawned.
                    var netplayer = playerManagerService.GetNetPlayerByNetplayId(player.ConnectionId);
                    if (netplayer == null || netplayer.Model == null)
                    {
                        continue;
                    }

                    target = (netplayer.Model.transform, netplayer.Rigidbody);
                }
                else
                {
                    target = (GameManager.Instance.player.transform, GameManager.Instance.player.playerMovement.rb);
                }

                var sqrDistance = (enemyPosition - target.transform.position).sqrMagnitude;
                if (sqrDistance < closestSqrDistance)
                {
                    closestSqrDistance = sqrDistance;
                    closestTarget = target;
                    closestNetplayId = player.ConnectionId;
                }
            }

            if (closestTarget.transform == null)
            {
                return; // nobody resolvable; leave whatever target was already set
            }

            currentTarget = closestTarget;
            currentTargetNetplayId = closestNetplayId;
        }

        /// <summary>Index in <see cref="TargetSwitcherManager"/>'s registry (for O(1) removal), or -1.</summary>
        internal int RegistryIndex { get; set; } = -1;

        internal uint CurrentTargetNetplayId => currentTargetNetplayId;

        /// <summary>Bypasses <see cref="CanSwitch"/>: a distant target beats a destroyed Rigidbody.
        /// <b>UNVERIFIED:</b> that the game tolerates a null <c>Enemy.target</c>.</summary>
        internal bool RetargetAwayFromDepartedPlayer()
        {
            if (enemy == null)
            {
                return false;
            }

            var departedId = currentTargetNetplayId;

            PickANewTarget();

            if (currentTarget.transform == null || currentTargetNetplayId == departedId)
            {
                currentTarget = (null, null);
                enemy.target = null;
                return false;
            }

            enemyData.Set("targetId", currentTargetNetplayId);
            enemy.target = currentTarget.rigidBody;
            return true;
        }

        /// <summary>PERF 1A: a deactivated pooled enemy stops ticking, as with a real <c>Update</c>.</summary>
        private void OnEnable()
        {
            TargetSwitcherManager.Register(this);
        }

        private void OnDisable()
        {
            TargetSwitcherManager.Unregister(this);
        }

        /// <summary>OnDestroy is known to fire on injected types here; the manager also drops Unity-null entries.</summary>
        private void OnDestroy()
        {
            TargetSwitcherManager.Unregister(this);
        }

        /// <summary>Driven by <see cref="TargetSwitcherManager"/> instead of a per-enemy <c>Update</c>.</summary>
        internal void Tick(float deltaTime)
        {
            if (enemy == null) return;

            timer += deltaTime;
            bool forceStealthRetarget = false;
            if (IsPlayerStealthed(currentTargetNetplayId))
            {
                var recordedTargetId = enemyData?.Get<uint?>("targetId");
                if (recordedTargetId.HasValue && recordedTargetId.Value != currentTargetNetplayId)
                {
                    currentTargetNetplayId = recordedTargetId.Value;
                    if (enemy.target != null)
                    {
                        currentTarget = (enemy.target.transform, enemy.target);
                    }
                }

                forceStealthRetarget = IsPlayerStealthed(currentTargetNetplayId)
                    && RewardStealthHelper.HasAnyVisibleAlivePlayer(playerManagerService);
            }

            if (timer >= delay || forceStealthRetarget)
            {
                if (!synchronizationService.HasNetplaySessionStarted()) return;

                var wasTargetStealthed = IsPlayerStealthed(currentTargetNetplayId);
                PickANewTarget();
                if (currentTarget.transform == null)
                {
                    ResetTimer();
                    return;
                }
                if (CanSwitch() || wasTargetStealthed)
                {
                    enemyData.Set("targetId", currentTargetNetplayId);
                    enemy.target = currentTarget.rigidBody;
                }
                ResetTimer();
            }
        }

        private bool CanSwitch()
        {
            if (enemyTransform == null) return false;

            // PERF 1C: cached transform, squared comparison.
            float sqrDistance = (enemyTransform.position - currentTarget.transform.position).sqrMagnitude;
            return sqrDistance <= switchMaxDistance * switchMaxDistance;
        }

        private void ResetTimer()
        {
            timer = 0f;
            delay = Random.Range(switchIntervalRange.min, switchIntervalRange.max);
        }
    }
}
