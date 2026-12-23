using System;
using System.Collections.Generic;
using Assets.Scripts.Utility;
using Microsoft.Extensions.DependencyInjection;
using OmniBonk.Common.Messages;
using OmniBonk.Common.Messages.GameNetworkMessages;
using OmniBonk.Common.Models;
using OmniBonk.Configuration;
using OmniBonk.Helpers;
using OmniBonk.Patches;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace OmniBonk.Services
{
    public interface ITeamPauseService
    {
        bool IsTeamPaused { get; }
        bool IsAllowingPauseTransition { get; }
        uint PausedByConnectionId { get; }
        string PausedByName { get; }
        int VotedCount { get; }
        int RequiredVoters { get; }
        bool HasLocalVoted { get; }
        event Action OnStateChanged;
        void Tick();
        void RequestToggle();
        void RequestSetPaused(bool paused, string reason = "");
        void OnReceivedTeamPauseStateChanged(TeamPauseStateChanged message);
        void OnParticipantsChanged();
        void SendCurrentStateToClient(uint connectionId);
        void Reset();
    }

    public class TeamPauseService : ITeamPauseService
    {
        private readonly IPlayerManagerService playerManagerService;
        private readonly INetTransport udpClientService;
        private readonly TeamPauseState state = new TeamPauseState();

        private GameObject bannerRoot;
        private Image bannerBg;
        private TextMeshProUGUI bannerText;
        private bool wasPausedLocally;
        private bool wasToggleKeyHeld;

        public TeamPauseService(
            IPlayerManagerService playerManagerService,
            INetTransport udpClientService)
        {
            this.playerManagerService = playerManagerService;
            this.udpClientService = udpClientService;
            EventManager.SubscribeTeamPauseStateChangedEvents(OnReceivedTeamPauseStateChanged);
        }

        public bool IsTeamPaused => state.IsTeamPaused;
        public bool IsAllowingPauseTransition { get; private set; }
        public uint PausedByConnectionId => state.PausedByConnectionId;
        public string PausedByName => state.PausedByName;
        public int VotedCount => state.VotedConnectionIds.Count;
        public int RequiredVoters => state.RequiredVoters > 0
            ? state.RequiredVoters
            : CountActiveParticipants();
        public bool HasLocalVoted => state.VotedConnectionIds.Count > 0
            && state.HasVoted(playerManagerService.GetLocalConnectionId());
        public event Action OnStateChanged;

        public void Tick()
        {
            var sync = Plugin.Services?.GetService<ISynchronizationService>();
            if (sync == null || !sync.HasNetplaySessionStarted() || sync.IsLoadingNextLevel())
            {
                if (bannerRoot != null && bannerRoot.activeSelf)
                {
                    bannerRoot.SetActive(false);
                }
                return;
            }

            if (state.IsTeamPaused && (!MyTime.paused || Time.timeScale > 0.001f))
            {
                ApplyLocalPauseState(playSfx: false);
            }

            if (state.IsTeamPaused || VotedCount > 0)
            {
                EnsureBannerCreated();
                UpdateBannerVisuals();
                if (bannerRoot != null && !bannerRoot.activeSelf)
                {
                    bannerRoot.SetActive(true);
                }
            }
            else if (bannerRoot != null && bannerRoot.activeSelf)
            {
                bannerRoot.SetActive(false);
            }

            var key = ModConfig.ParseKeyCode(ModConfig.TeamPauseKey, KeyCode.F9);
            var keyHeld = key != KeyCode.None
                && BepInEx.Unity.IL2CPP.UnityEngine.Input.GetKeyInt((BepInEx.Unity.IL2CPP.UnityEngine.KeyCode)key);
            if (keyHeld && !wasToggleKeyHeld && !IsTypingInTextInput())
            {
                RequestToggle();
            }
            wasToggleKeyHeld = keyHeld;
        }

        public void RequestToggle()
        {
            RequestSetPaused(!state.IsTeamPaused, "vote");
        }

        public void RequestSetPaused(bool paused, string reason = "")
        {
            var sync = Plugin.Services?.GetService<ISynchronizationService>();
            if (sync == null || !sync.HasNetplaySessionStarted() || sync.IsLoadingNextLevel())
            {
                return;
            }

            var localId = playerManagerService.GetLocalConnectionId();
            var localPlayer = playerManagerService.GetLocalPlayer();
            var localName = string.IsNullOrWhiteSpace(localPlayer?.Name) ? $"Игрок {localId}" : localPlayer.Name;
            var effectiveReason = string.IsNullOrWhiteSpace(reason) ? "vote" : reason;

            if (sync.IsServerMode() == true)
            {
                var activeIds = BuildActiveParticipantIds();
                var authoritative = state.ApplyHostVote(localId, localName, activeIds);
                udpClientService.SendToAllClients(authoritative, NetDelivery.ReliableOrdered);
                ApplyLocalPauseState(playSfx: true);
                OnStateChanged?.Invoke();
            }
            else
            {
                var request = new TeamPauseStateChanged
                {
                    IsPaused = paused,
                    TriggeredById = localId,
                    TriggeredByName = localName,
                    Reason = effectiveReason
                };
                udpClientService.SendToHost(request, NetDelivery.ReliableOrdered);
            }
        }

        public void OnReceivedTeamPauseStateChanged(TeamPauseStateChanged message)
        {
            if (message == null)
            {
                return;
            }

            var sync = Plugin.Services?.GetService<ISynchronizationService>();
            if (sync == null || !sync.HasNetplaySessionInitialized())
            {
                return;
            }

            if (sync.IsServerMode() == true)
            {
                var requesterName = string.IsNullOrWhiteSpace(message.TriggeredByName)
                    ? (playerManagerService.GetPlayer(message.TriggeredById)?.Name ?? $"Игрок {message.TriggeredById}")
                    : message.TriggeredByName;
                var activeIds = BuildActiveParticipantIds();
                var authoritative = state.ApplyHostVote(message.TriggeredById, requesterName, activeIds);
                udpClientService.SendToAllClients(authoritative, NetDelivery.ReliableOrdered);
                ApplyLocalPauseState(playSfx: true);
                OnStateChanged?.Invoke();
                return;
            }

            state.ApplyRemoteState(message);
            ApplyLocalPauseState(playSfx: true);
            OnStateChanged?.Invoke();
        }

        public void OnParticipantsChanged()
        {
            var sync = Plugin.Services?.GetService<ISynchronizationService>();
            if (sync == null || !sync.HasNetplaySessionInitialized() || sync.IsServerMode() != true)
            {
                return;
            }

            var activeIds = BuildActiveParticipantIds();
            var authoritative = state.ReconcileParticipants(activeIds);
            if (authoritative == null)
            {
                return;
            }

            udpClientService.SendToAllClients(authoritative, NetDelivery.ReliableOrdered);
            ApplyLocalPauseState(playSfx: true);
            OnStateChanged?.Invoke();
        }

        public void SendCurrentStateToClient(uint connectionId)
        {
            if (!state.IsTeamPaused && VotedCount == 0)
            {
                return;
            }

            var votes = state.VotedConnectionIds;
            var votedCopy = new uint[votes.Count];
            var i = 0;
            foreach (var id in votes)
            {
                votedCopy[i++] = id;
            }

            var msg = new TeamPauseStateChanged
            {
                IsPaused = state.IsTeamPaused,
                TriggeredById = state.PausedByConnectionId,
                TriggeredByName = state.PausedByName,
                Reason = state.IsTeamPaused ? "stasis_rejoin" : "vote",
                VotedConnectionIds = votedCopy,
                RequiredVoters = state.RequiredVoters
            };
            udpClientService.SendToClient(connectionId, msg);
        }

        public void Reset()
        {
            var wasPaused = state.IsTeamPaused || wasPausedLocally;
            state.Reset();
            wasPausedLocally = false;

            if (wasPaused)
            {
                IsAllowingPauseTransition = true;
                try
                {
                    if (!SpawnPlayerPortalPatches.IsWaitingForStageReady)
                    {
                        MyTime.Unpause();
                        if (Time.timeScale == 0f)
                        {
                            Time.timeScale = 1f;
                        }
                    }
                }
                finally
                {
                    IsAllowingPauseTransition = false;
                }
            }

            if (bannerRoot != null)
            {
                bannerRoot.SetActive(false);
            }

            OnStateChanged?.Invoke();
        }

        private List<uint> BuildActiveParticipantIds()
        {
            var stasis = Plugin.Services?.GetService<IPlayerStasisService>();
            var ids = new List<uint>();
            var players = playerManagerService.GetAllPlayers();
            if (players == null)
            {
                return ids;
            }

            foreach (var p in players)
            {
                if (p == null)
                {
                    continue;
                }

                if (stasis != null && stasis.IsInStasis(p.ConnectionId))
                {
                    continue;
                }

                if (!ids.Contains(p.ConnectionId))
                {
                    ids.Add(p.ConnectionId);
                }
            }

            return ids;
        }

        private int CountActiveParticipants()
        {
            var stasis = Plugin.Services?.GetService<IPlayerStasisService>();
            var count = 0;
            var players = playerManagerService.GetAllPlayers();
            if (players == null)
            {
                return 0;
            }

            foreach (var p in players)
            {
                if (p == null)
                {
                    continue;
                }

                if (stasis != null && stasis.IsInStasis(p.ConnectionId))
                {
                    continue;
                }

                count++;
            }

            return count;
        }

        private void ApplyLocalPauseState(bool playSfx)
        {
            var paused = state.IsTeamPaused;
            var changed = paused != wasPausedLocally;
            wasPausedLocally = paused;

            IsAllowingPauseTransition = true;
            try
            {
                if (paused)
                {
                    MyTime.Pause();
                    Time.timeScale = 0f;
                }
                else if (changed && !SpawnPlayerPortalPatches.IsWaitingForStageReady)
                {
                    MyTime.Unpause();
                    if (Time.timeScale == 0f)
                    {
                        Time.timeScale = 1f;
                    }
                }
            }
            finally
            {
                IsAllowingPauseTransition = false;
            }

            if (paused || VotedCount > 0)
            {
                EnsureBannerCreated();
                UpdateBannerVisuals();
                if (bannerRoot != null && !bannerRoot.activeSelf)
                {
                    bannerRoot.SetActive(true);
                }
            }
            else if (bannerRoot != null && bannerRoot.activeSelf)
            {
                bannerRoot.SetActive(false);
            }

            if (playSfx && changed)
            {
                TryPlayUiSfx();
            }
        }

        private void EnsureBannerCreated()
        {
            if (bannerRoot != null)
            {
                return;
            }

            bannerRoot = new GameObject("OmniBonk_TeamPauseBanner");
            bannerRoot.hideFlags = HideFlags.HideAndDontSave;
            UnityEngine.Object.DontDestroyOnLoad(bannerRoot);

            var canvas = bannerRoot.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 5000;

            var scaler = bannerRoot.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);

            var panelGo = new GameObject("BannerPanel");
            panelGo.transform.SetParent(bannerRoot.transform, false);
            var panelRect = panelGo.AddComponent<RectTransform>();
            panelRect.anchorMin = new Vector2(0.14f, 0.905f);
            panelRect.anchorMax = new Vector2(0.86f, 0.965f);
            panelRect.offsetMin = Vector2.zero;
            panelRect.offsetMax = Vector2.zero;

            bannerBg = panelGo.AddComponent<Image>();
            bannerBg.color = new Color(0.06f, 0.08f, 0.12f, 0.85f);
            bannerBg.raycastTarget = false;

            var textGo = new GameObject("BannerText");
            textGo.transform.SetParent(panelGo.transform, false);
            var textRect = textGo.AddComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(14f, 4f);
            textRect.offsetMax = new Vector2(-14f, -4f);

            bannerText = textGo.AddComponent<TextMeshProUGUI>();
            UiFontHelper.ApplyGameFont(bannerText);
            bannerText.fontSize = 21f;
            bannerText.enableAutoSizing = true;
            bannerText.fontSizeMin = 14f;
            bannerText.fontSizeMax = 21f;
            bannerText.fontStyle = FontStyles.Bold;
            bannerText.alignment = TextAlignmentOptions.Center;
            bannerText.color = new Color(1f, 0.92f, 0.55f, 1f);
            bannerText.enableWordWrapping = false;
            bannerText.raycastTarget = false;
        }

        private void UpdateBannerVisuals()
        {
            if (bannerText == null || bannerBg == null)
            {
                return;
            }

            var key = ModConfig.ParseKeyCode(ModConfig.TeamPauseKey, KeyCode.F9);
            var voted = VotedCount;
            var req = RequiredVoters;
            var localVoted = HasLocalVoted;

            if (!state.IsTeamPaused)
            {
                bannerText.text = $"⏸ Запрос паузы: {voted}/{req} — нажмите {key} ({(localVoted ? "отменить" : "поддержать")})";
                bannerText.color = new Color(0.95f, 0.96f, 1f, 1f);
                bannerBg.color = new Color(0.06f, 0.08f, 0.12f, 0.78f);
            }
            else
            {
                bannerText.text = $"⏸ ПАУЗА КОМАНДЫ ({voted}/{req} за продолжение) — нажмите {key} ({(localVoted ? "отменить" : "продолжить")})";
                bannerText.color = new Color(1f, 0.92f, 0.55f, 1f);
                var pulse = 0.88f + 0.12f * Mathf.Sin(Time.unscaledTime * 3.2f);
                bannerBg.color = new Color(0.06f, 0.08f, 0.12f, 0.84f * pulse);
            }
        }

        private static void TryPlayUiSfx()
        {
            try
            {
                var audio = AudioManager.Instance;
                var sounds = audio?.uiSelect?.sounds;
                if (audio != null && sounds != null && sounds.Length > 0 && sounds[0] != null)
                {
                    audio.PlaySfx(sounds[0]);
                }
            }
            catch
            {
            }
        }

        private static bool IsTypingInTextInput()
        {
            try
            {
                var selected = EventSystem.current?.currentSelectedGameObject;
                if (selected == null)
                {
                    return false;
                }

                return selected.GetComponent<TMP_InputField>() != null
                    || selected.GetComponent<InputField>() != null;
            }
            catch
            {
                return false;
            }
        }
    }
}
