using SdtdServerKit.FunctionSettings;
using SdtdServerKit.Managers;
using SdtdServerKit.Triggers;
using SdtdServerKit.Variables;

namespace SdtdServerKit.Functions
{
    /// <summary>
    /// 游戏公告
    /// </summary>
    public class GameNotice : FunctionBase<GameNoticeSettings>
    {
        private readonly SubTimer _timer;
        private int _lastRotatingIndex;
        /// <inheritdoc/>
        public GameNotice()
        {
            _timer = new SubTimer(SendRotatingNotice);
        }
        /// <inheritdoc/>
        protected override void OnDisableFunction()
        {
            GlobalTimer.UnregisterSubTimer(_timer);
            ModEventHub.PlayerSpawnedInWorld -= OnPlayerSpawnedInWorld;
            ModEventHub.SkyChanged -= OnSkyChanged;
        }
        /// <inheritdoc/>
        protected override void OnEnableFunction()
        {
            GlobalTimer.RegisterSubTimer(_timer);
            ModEventHub.PlayerSpawnedInWorld += OnPlayerSpawnedInWorld;
            ModEventHub.SkyChanged += OnSkyChanged;
        }
        /// <inheritdoc/>
        protected override void OnSettingsChanged()
        {
            _timer.Interval = Math.Max(1, Settings.RotatingInterval);
            _timer.IsEnabled = Settings.IsEnabled;
            _lastRotatingIndex = 0;
        }

        private static void DispatchGlobalChatLines(string? rawMessage)
        {
            if (string.IsNullOrWhiteSpace(rawMessage))
            {
                return;
            }

            string senderName = ConfigManager.GlobalSettings.GlobalServerName;
            if (string.IsNullOrEmpty(senderName))
            {
                senderName = Localization.Get("xuiChatServer", false);
            }

            string[] lines = rawMessage!.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string rawLine in lines)
            {
                string line = rawLine.TrimEnd();
                if (string.IsNullOrWhiteSpace(line)) continue;
                string formatted = global::Utils.CreateGameMessage(senderName, line);
                void SendOne()
                {
                    GameManager.Instance.ChatMessageServer(
                        ModApi.CmdExecuteDelegate,
                        EChatType.Global,
                        _senderEntityId: -1,
                        formatted,
                        null,
                        EMessageSender.None);
                }

                if (ThreadManager.IsMainThread())
                {
                    SendOne();
                }
                else
                {
                    ModApi.MainThreadSyncContext.Send(_ => SendOne(), null);
                }
            }
        }

        private void OnPlayerSpawnedInWorld(SpawnedPlayer spawnedPlayer)
        {
            try
            {
                switch (spawnedPlayer.RespawnType)
                {
                    // New player spawning
                    case Models.RespawnType.EnterMultiplayer:
                    // Old player spawning
                    case Models.RespawnType.JoinMultiplayer:
                        if (!string.IsNullOrWhiteSpace(Settings.WelcomeNotice))
                        {
                            string formatted = FormatCmd(Settings.WelcomeNotice, spawnedPlayer);
                            string senderName = ConfigManager.GlobalSettings.WhisperServerName;
                            if (string.IsNullOrEmpty(senderName))
                            {
                                senderName = Localization.Get("xuiChatServer", false);
                            }
                            foreach (string rawLine in formatted.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
                            {
                                string line = rawLine.TrimEnd();
                                if (string.IsNullOrWhiteSpace(line)) continue;
                                var cInfo = ConsoleHelper.ParseParamIdOrName(spawnedPlayer.PlayerId);
                                if (cInfo != null)
                                {
                                    string msg = global::Utils.CreateGameMessage(senderName, line);
                                    void SendPm()
                                    {
                                        GameManager.Instance.ChatMessageServer(
                                            ModApi.CmdExecuteDelegate,
                                            EChatType.Whisper,
                                            _senderEntityId: -1,
                                            msg,
                                            new List<int> { cInfo.entityId },
                                            EMessageSender.None);
                                    }
                                    if (ThreadManager.IsMainThread()) SendPm();
                                    else ModApi.MainThreadSyncContext.Send(_ => SendPm(), null);
                                }
                            }
                        }
                        break;
                }
            }
            catch (Exception ex)
            {
                CustomLogger.Warn(ex, "Error in GameNotice.PlayerSpawnedInWorld");
            }
        }

        private void SendRotatingNotice()
        {
            try
            {
                if(LivePlayerManager.Count == 0)
                {
                    return;
                }

                var rotatingNotices = Settings.RotatingNotices;
                if (rotatingNotices != null && rotatingNotices.Length > 0)
                {
                    if(_lastRotatingIndex >= rotatingNotices.Length)
                    {
                        _lastRotatingIndex = 0;
                    }

                    string message = rotatingNotices[_lastRotatingIndex];
                    _lastRotatingIndex++;

                    if(string.IsNullOrWhiteSpace(message) == false)
                    {
                        DispatchGlobalChatLines(FormatCmd(message));
                    }
                }
            }
            catch (Exception ex)
            {
                CustomLogger.Warn(ex, "Error in GameNotice.SendRotatingNotice");
            }
        }

        private string FormatCmd(string message, SpawnedPlayer? spawnedPlayer = null)
        {
            var changed = SkyChangeTrigger.LatestSkyState;
            var gameNoticeVariables = new GameNoticeVariables()
            {
                BloodMoonDays = changed.BloodMoonDaysRemaining,
                BloodMoonStartTime = changed.DuskHour + ":00",
                BloodMoonEndTime = changed.DawnHour + ":00"
            };

            message = StringTemplate.Render(message, gameNoticeVariables);

            if (spawnedPlayer == null)
            {
                return message;
            }

            return base.FormatCmd(message, spawnedPlayer);
        }

        private void OnSkyChanged(SkyChanged changed)
        {
            try
            {
                var gameNoticeVariables = new GameNoticeVariables()
                {
                    BloodMoonDays = changed.BloodMoonDaysRemaining,
                    BloodMoonStartTime = changed.DuskHour + ":00",
                    BloodMoonEndTime = changed.DawnHour + ":00"
                };

                // 黎明
                if (changed.SkyChangeEventType == SkyChangeEventType.Dawn)
                {
                    if (changed.BloodMoonDaysRemaining == 0)
                    {
                        if(string.IsNullOrEmpty(Settings.BloodMoonNotice2) == false)
                        {
                            DispatchGlobalChatLines(StringTemplate.Render(Settings.BloodMoonNotice2, gameNoticeVariables));
                        }
                    }
                    else
                    {
                        if(string.IsNullOrEmpty(Settings.BloodMoonNotice1) == false)
                        {
                            DispatchGlobalChatLines(StringTemplate.Render(Settings.BloodMoonNotice1, gameNoticeVariables));
                        }
                    }
                }
                // 黄昏
                else if (changed.SkyChangeEventType == SkyChangeEventType.Dusk)
                {
                    if (changed.BloodMoonDaysRemaining == 0)
                    {
                        if (string.IsNullOrEmpty(Settings.BloodMoonNotice3) == false)
                        {
                            DispatchGlobalChatLines(StringTemplate.Render(Settings.BloodMoonNotice3, gameNoticeVariables));
                        }
                    }
                    else
                    {
                        if (string.IsNullOrEmpty(Settings.BloodMoonNotice1) == false)
                        {
                            DispatchGlobalChatLines(StringTemplate.Render(Settings.BloodMoonNotice1, gameNoticeVariables));
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                CustomLogger.Warn(ex, "Error in GameNotice.OnSkyChanged");
            }
        }

    }
}