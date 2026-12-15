using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Threading;
using System.Windows.Forms;
using UltimateAlarm.Core;

namespace UltimateAlarm.UI
{
    internal sealed class AlarmEditorDialog : DarkChromeForm
    {
        public AlarmItem Result { get; private set; }

        private ModernTimePicker _dtTime;
        private ModernDatePicker _dtOneShotDate;
        private ModernTextBox _txtLabel;
        private ModernComboBox _cmbSound;
        private ModernTextBox _txtWav;
        private ModernComboBox _cmbChallenge;
        private ModernSlider _trkVolume;
        private ModernNumeric _numVolume;
        private ModernNumeric _numCatchup;
        private ModernNumeric _numSnooze;
        private ModernButton[] _dayButtons;
        private bool[] _daySelected;
        private ModernButton _btnPreview;
        private readonly object _previewLock = new object();
        private ManualResetEvent _previewStop;
        private Icon _dialogIcon;
        private readonly string _timeZoneId;

        public AlarmEditorDialog(AlarmItem existing)
            : this(existing, null)
        {
        }

        public AlarmEditorDialog(AlarmItem existing, string timeZoneId)
            : base(false, false, false, true)
        {
            _timeZoneId = timeZoneId;
            Result = existing != null ? CloneItem(existing) : new AlarmItem();
            Text = existing != null ? "Edit Alarm" : "New Alarm";
            Size = new Size(564, 616);
            StartPosition = FormStartPosition.CenterParent;

            _dialogIcon = UiTheme.CreateAppIcon(false, 32);
            Icon = _dialogIcon;
            RefreshChromeIcon(_dialogIcon);

            BuildLayout(existing);
        }

        private void BuildLayout(AlarmItem existing)
        {
            Panel content = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.BgCanvas,
                Padding = new Padding(24, 12, 24, 12)
            };

            Label lblHead = new Label
            {
                Text = existing != null ? "Update Alarm Schedule" : "Create Bulletproof Alarm",
                Font = UiTheme.FontTitle,
                ForeColor = UiTheme.TextPrimary,
                Location = new Point(24, 8),
                AutoSize = true
            };
            Label lblSub = new Label
            {
                Text = "Configure wake time, repeat pattern, audio preset, and dismiss challenge.",
                Font = UiTheme.FontSmall,
                ForeColor = UiTheme.TextSecondary,
                Location = new Point(24, 36),
                AutoSize = true
            };
            content.Controls.AddRange(new Control[] { lblHead, lblSub });

            int y = 72;
            AddFieldLabel(content, "Alarm Time (24h)", 24, y + 8);
            _dtTime = new ModernTimePicker
            {
                Location = new Point(168, y),
                Size = new Size(116, 36),
                Value = new DateTime(2026, 1, 1, existing != null ? existing.Hour : 7, existing != null ? existing.Minute : 0, 0)
            };
            content.Controls.Add(_dtTime);

            AddFieldLabel(content, "One-Shot", 304, y + 8);
            DateTime defDate = TrustedClock.GetNow(_timeZoneId).Date;
            if (!string.IsNullOrEmpty(Result.OneShotDate))
            {
                DateTime parsedDate;
                if (DateTime.TryParseExact(Result.OneShotDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsedDate))
                {
                    defDate = parsedDate;
                }
            }
            _dtOneShotDate = new ModernDatePicker
            {
                Location = new Point(380, y),
                Size = new Size(156, 36),
                Value = defDate
            };
            content.Controls.Add(_dtOneShotDate);

            y += 50;
            AddFieldLabel(content, "Label", 24, y + 6);
            _txtLabel = new ModernTextBox
            {
                Location = new Point(168, y),
                Size = new Size(368, 32),
                Text = Result.Label ?? "Wake up"
            };
            content.Controls.Add(_txtLabel);

            y += 46;
            AddFieldLabel(content, "Repeat Days", 24, y + 6);
            string[] dayNames = new string[] { "Su", "Mo", "Tu", "We", "Th", "Fr", "Sa" };
            _dayButtons = new ModernButton[7];
            _daySelected = new bool[7];
            for (int i = 0; i < 7; i++)
            {
                int idx = i;
                bool active = Result.DaysOfWeek != null && Array.IndexOf(Result.DaysOfWeek, i) >= 0;
                _daySelected[i] = active;
                ModernButton btn = new ModernButton
                {
                    Text = dayNames[i],
                    Location = new Point(168 + i * 53, y),
                    Size = new Size(46, 30),
                    Tone = active ? ButtonTone.Primary : ButtonTone.Secondary,
                    CornerRadius = 6
                };
                btn.Click += delegate
                {
                    _daySelected[idx] = !_daySelected[idx];
                    btn.Tone = _daySelected[idx] ? ButtonTone.Primary : ButtonTone.Secondary;
                    UpdateDatePickerEnabled();
                };
                _dayButtons[i] = btn;
                content.Controls.Add(btn);
            }

            y += 38;
            ModernButton btnOnce = new ModernButton { Text = "Once", Location = new Point(168, y), Size = new Size(74, 26), Font = UiTheme.FontSmallBold };
            btnOnce.Click += delegate { SetDayMask(new int[0]); };
            ModernButton btnWeekdays = new ModernButton { Text = "Weekdays", Location = new Point(250, y), Size = new Size(94, 26), Font = UiTheme.FontSmallBold };
            btnWeekdays.Click += delegate { SetDayMask(new int[] { 1, 2, 3, 4, 5 }); };
            ModernButton btnDaily = new ModernButton { Text = "Every Day", Location = new Point(352, y), Size = new Size(94, 26), Font = UiTheme.FontSmallBold };
            btnDaily.Click += delegate { SetDayMask(new int[] { 0, 1, 2, 3, 4, 5, 6 }); };
            content.Controls.AddRange(new Control[] { btnOnce, btnWeekdays, btnDaily });
            UpdateDatePickerEnabled();

            y += 42;
            AddFieldLabel(content, "Sound Preset", 24, y + 6);
            _cmbSound = new ModernComboBox { Location = new Point(168, y), Width = 264 };
            string targetPreset = string.IsNullOrEmpty(Result.SoundPreset) ? "KlaxonPulse" : Result.SoundPreset;
            int soundSelIdx = 0;
            for (int i = 0; i < AudioRouter.BuiltInPresets.Length; i++)
            {
                int idx = _cmbSound.AddItem(AudioRouter.BuiltInPresets[i]);
                if (string.Equals(AudioRouter.BuiltInPresets[i].Id, targetPreset, StringComparison.OrdinalIgnoreCase))
                {
                    soundSelIdx = idx;
                }
            }
            int customIdx = _cmbSound.AddItem(new AudioRouter.SoundPresetInfo("CustomWav", "Custom WAV File...", "Custom WAV"));
            if (string.Equals("CustomWav", targetPreset, StringComparison.OrdinalIgnoreCase))
            {
                soundSelIdx = customIdx;
            }
            _cmbSound.SelectedIndex = soundSelIdx;

            _btnPreview = new ModernButton { Text = "Preview", Glyph = UiGlyph.Play, Location = new Point(440, y), Size = new Size(96, 32), Tone = ButtonTone.Secondary, Font = UiTheme.FontSmallBold };
            _btnPreview.Click += delegate { TogglePreview(); };
            content.Controls.AddRange(new Control[] { _cmbSound, _btnPreview });

            y += 44;
            AddFieldLabel(content, "Custom WAV", 24, y + 6);
            _txtWav = new ModernTextBox { Location = new Point(168, y), Size = new Size(264, 32), Text = Result.CustomWavPath ?? "" };
            ModernButton btnBrowse = new ModernButton { Text = "Browse", Location = new Point(440, y), Size = new Size(96, 32), Font = UiTheme.FontSmallBold };
            btnBrowse.Click += delegate
            {
                using (OpenFileDialog ofd = new OpenFileDialog { Filter = "WAV Files (*.wav)|*.wav" })
                {
                    if (ofd.ShowDialog(this) == DialogResult.OK)
                    {
                        _txtWav.Text = ofd.FileName;
                        _cmbSound.SelectedIndex = _cmbSound.ItemCount - 1;
                    }
                }
            };
            content.Controls.AddRange(new Control[] { _txtWav, btnBrowse });

            y += 46;
            AddFieldLabel(content, "Alarm Volume", 24, y + 6);
            AlarmConfig globalCfg = new AlarmStore().LoadConfig();
            int initialVol = Result.VolumePercent > 0
                ? AudioRouter.ClampVolumePercent(Result.VolumePercent)
                : AudioRouter.ClampVolumePercent(globalCfg.AlarmVolumePercent);

            _trkVolume = new ModernSlider
            {
                Location = new Point(162, y + 2),
                Width = 270,
                Minimum = AudioRouter.MinVolumePercent,
                Maximum = 100,
                Value = initialVol
            };
            _numVolume = new ModernNumeric
            {
                Location = new Point(440, y),
                Size = new Size(96, 32),
                Minimum = AudioRouter.MinVolumePercent,
                Maximum = 100,
                Suffix = "%",
                Value = initialVol
            };
            _trkVolume.Scroll += delegate { _numVolume.Value = _trkVolume.Value; };
            _numVolume.ValueChanged += delegate
            {
                int v = _numVolume.Value;
                if (_trkVolume.Value != v) _trkVolume.Value = v;
            };
            content.Controls.AddRange(new Control[] { _trkVolume, _numVolume });

            y += 46;
            AddFieldLabel(content, "Dismiss Challenge", 24, y + 6);
            _cmbChallenge = new ModernComboBox { Location = new Point(168, y), Width = 200 };
            _cmbChallenge.AddItems("Math", "TypeCode", "Pin", "None");
            _cmbChallenge.SelectedItem = string.IsNullOrEmpty(Result.ChallengeType) ? "Math" : Result.ChallengeType;
            if (_cmbChallenge.SelectedIndex < 0) _cmbChallenge.SelectedIndex = 0;
            content.Controls.Add(_cmbChallenge);

            y += 46;
            AddFieldLabel(content, "Boot Catch-up", 24, y + 6);
            _numCatchup = new ModernNumeric
            {
                Location = new Point(168, y),
                Size = new Size(94, 32),
                Minimum = 5,
                Maximum = 180,
                Suffix = "m",
                Value = Math.Max(5, Math.Min(180, Result.BootCatchupMinutes > 0 ? Result.BootCatchupMinutes : 45))
            };

            AddFieldLabel(content, "Snooze", 290, y + 6);
            _numSnooze = new ModernNumeric
            {
                Location = new Point(352, y),
                Size = new Size(94, 32),
                Minimum = 0,
                Maximum = 30,
                Suffix = "m",
                Value = Math.Max(0, Math.Min(30, Result.SnoozeMinutes))
            };
            content.Controls.AddRange(new Control[] { _numCatchup, _numSnooze });

            // Footer Bar
            Panel footer = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 58,
                BackColor = UiTheme.BgShell
            };
            footer.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(UiTheme.BorderSubtle, 1f))
                {
                    e.Graphics.DrawLine(p, 0, 0, footer.Width, 0);
                }
            };

            ModernButton btnOk = new ModernButton { Text = "Save Alarm", Location = new Point(414, 12), Size = new Size(122, 34), Tone = ButtonTone.Primary };
            btnOk.Click += delegate { SaveAndClose(); };
            ModernButton btnCancel = new ModernButton { Text = "Cancel", Location = new Point(314, 12), Size = new Size(92, 34), Tone = ButtonTone.Secondary, DialogResult = DialogResult.Cancel };

            footer.Controls.AddRange(new Control[] { btnCancel, btnOk });

            BodyHost.Controls.Add(content);
            BodyHost.Controls.Add(footer);
            AcceptButton = btnOk;
            CancelButton = btnCancel;
        }

        private void AddFieldLabel(Control parent, string text, int x, int y)
        {
            Label lbl = new Label { Text = text, Location = new Point(x, y), AutoSize = true, ForeColor = UiTheme.TextSecondary, Font = UiTheme.FontBodyBold, UseMnemonic = false };
            parent.Controls.Add(lbl);
        }

        private void SetDayMask(int[] days)
        {
            for (int i = 0; i < 7; i++)
            {
                bool on = Array.IndexOf(days, i) >= 0;
                _daySelected[i] = on;
                _dayButtons[i].Tone = on ? ButtonTone.Primary : ButtonTone.Secondary;
            }
            UpdateDatePickerEnabled();
        }

        private void UpdateDatePickerEnabled()
        {
            bool anyDay = false;
            for (int i = 0; i < 7; i++) if (_daySelected[i]) anyDay = true;
            _dtOneShotDate.Enabled = !anyDay;
        }

        private string GetSelectedSoundPresetId()
        {
            AudioRouter.SoundPresetInfo info = _cmbSound.SelectedItem as AudioRouter.SoundPresetInfo;
            if (info != null) return info.Id;
            return _cmbSound.SelectedItem != null ? _cmbSound.SelectedItem.ToString() : "KlaxonPulse";
        }

        private void TogglePreview()
        {
            lock (_previewLock)
            {
                if (_previewStop != null)
                {
                    try { _previewStop.Set(); } catch { }
                    return;
                }
            }

            string preset = GetSelectedSoundPresetId();
            string wav = _txtWav.Text.Trim();
            if (string.Equals(preset, "CustomWav", StringComparison.OrdinalIgnoreCase))
            {
                string wavErr = null;
                if (string.IsNullOrEmpty(wav) || !SecurityHelper.IsSafeLocalWavPath(wav, out wavErr) || !System.IO.File.Exists(wav))
                {
                    MessageBox.Show(string.IsNullOrEmpty(wav) ? "Please browse and select a local .wav file first." : (wavErr ?? "Selected .wav file was not found."),
                        "Custom WAV", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }

            ManualResetEvent stopHandle = new ManualResetEvent(false);
            lock (_previewLock)
            {
                _previewStop = stopHandle;
            }
            _btnPreview.Text = "Stop";
            _btnPreview.Glyph = UiGlyph.Stop;
            _btnPreview.Tone = ButtonTone.Danger;

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    AlarmConfig cfg = new AlarmStore().LoadConfig();
                    int vol = _numVolume.Value;
                    ActiveRingState r = new ActiveRingState
                    {
                        SoundPreset = preset,
                        CustomWavPath = wav,
                        ForceFullVolume = true,
                        TargetVolumePercent = vol,
                        IsTest = true
                    };
                    AudioRouter.PlayAlarmLoop(cfg, r, stopHandle, 4);
                }
                finally
                {
                    lock (_previewLock)
                    {
                        if (_previewStop == stopHandle)
                        {
                            _previewStop = null;
                        }
                    }
                    try { stopHandle.Dispose(); } catch { }
                    if (!IsDisposed)
                    {
                        try
                        {
                            BeginInvoke((MethodInvoker)delegate
                            {
                                _btnPreview.Text = "Preview";
                                _btnPreview.Glyph = UiGlyph.Play;
                                _btnPreview.Tone = ButtonTone.Secondary;
                            });
                        }
                        catch { }
                    }
                }
            });
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            lock (_previewLock)
            {
                if (_previewStop != null)
                {
                    try { _previewStop.Set(); } catch { }
                }
            }
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (_dialogIcon != null) { try { _dialogIcon.Dispose(); } catch { } _dialogIcon = null; }
            base.OnFormClosed(e);
        }

        private void SaveAndClose()
        {
            string wav = _txtWav.Text.Trim();
            string wavErr;
            if (!SecurityHelper.IsSafeLocalWavPath(wav, out wavErr))
            {
                MessageBox.Show(wavErr, "Invalid Custom WAV Path", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            Result.Hour = _dtTime.Hour;
            Result.Minute = _dtTime.Minute;
            Result.Label = string.IsNullOrWhiteSpace(_txtLabel.Text) ? "Alarm" : _txtLabel.Text.Trim();

            List<int> days = new List<int>();
            for (int i = 0; i < 7; i++)
            {
                if (_daySelected[i]) days.Add(i);
            }
            Result.DaysOfWeek = days.ToArray();
            if (Result.IsOneShot())
            {
                DateTime trustedNow = TrustedClock.GetNow(_timeZoneId);
                DateTime targetDate = _dtOneShotDate.Value.Date;
                DateTime occ = new DateTime(targetDate.Year, targetDate.Month, targetDate.Day, Result.Hour, Result.Minute, 0);
                if (occ <= trustedNow && targetDate == trustedNow.Date)
                {
                    occ = occ.AddDays(1);
                }
                Result.OneShotDate = occ.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }
            else
            {
                Result.OneShotDate = null;
            }
            Result.Enabled = true;
            Result.SoundPreset = GetSelectedSoundPresetId();
            Result.CustomWavPath = wav;
            Result.ChallengeType = _cmbChallenge.SelectedItem != null ? _cmbChallenge.SelectedItem.ToString() : "Math";
            Result.BootCatchupMinutes = _numCatchup.Value;
            Result.SnoozeMinutes = _numSnooze.Value;
            Result.VolumePercent = AudioRouter.ClampVolumePercent(_numVolume.Value);
            Result.ForceFullVolume = true;
            DialogResult = DialogResult.OK;
            Close();
        }

        private static AlarmItem CloneItem(AlarmItem src)
        {
            return JsonHelper.Deserialize<AlarmItem>(JsonHelper.Serialize(src));
        }
    }

    internal sealed class RingChallengeForm : DarkChromeForm
    {
        private readonly ActiveRingState _ring;
        private readonly AlarmConfig _config;
        private readonly string _expectedAnswer;
        private readonly bool _isPinChallenge;
        private readonly DateTime _openedUtc = DateTime.UtcNow;

        private ModernTextBox _txtAnswer;
        private Label _lblTimer;
        private Label _lblError;
        private Panel _pulseHeader;
        private System.Windows.Forms.Timer _uiTimer;
        private Icon _ringIcon;
        private bool _pulseFlip;
        private bool _allowClose;
        private int _tickCounter;

        public RingChallengeForm(ActiveRingState ring, AlarmConfig config)
            : base(false, false, false, false)
        {
            _ring = ring;
            _config = config;
            Text = "ALARM RINGING - " + ring.Label;
            Size = new Size(520, 380);
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;

            _ringIcon = UiTheme.CreateAppIcon(true, 32);
            Icon = _ringIcon;
            RefreshChromeLogo(true);

            SetTitleBarColor(UiTheme.DangerDark);
            BodyHost.BackColor = Color.FromArgb(24, 13, 17);

            _pulseHeader = new Panel { Dock = DockStyle.Top, Height = 64, BackColor = UiTheme.DangerDark, Padding = new Padding(22, 6, 22, 10) };
            Label lblTitle = new Label
            {
                Text = "ALARM RINGING: " + (ring.Label ?? "Alarm"),
                Font = UiTheme.FontTitle,
                ForeColor = Color.White,
                Dock = DockStyle.Top,
                Height = 28
            };
            int activeVol = AudioRouter.ResolveTargetVolumePercent(config, ring);
            _lblTimer = new Label
            {
                Text = activeVol + "% Speaker Volume Active  ·  Elapsed: 00:00",
                Font = UiTheme.FontSmallBold,
                ForeColor = Color.FromArgb(254, 202, 202),
                Dock = DockStyle.Bottom,
                Height = 20
            };
            _pulseHeader.Controls.Add(lblTitle);
            _pulseHeader.Controls.Add(_lblTimer);
            BodyHost.Controls.Add(_pulseHeader);

            string prompt;
            bool isPin;
            if (!ring.IsTest && !string.IsNullOrEmpty(ring.ChallengePrompt))
            {
                prompt = ring.ChallengePrompt;
                isPin = ring.RequiresPin;
                _expectedAnswer = "";
            }
            else
            {
                _expectedAnswer = GenerateChallenge(ring.ChallengeType, config, out prompt, out isPin);
            }
            _isPinChallenge = isPin;

            Label lblPrompt = new Label
            {
                Text = prompt,
                Font = new Font("Segoe UI Semibold", 13f),
                ForeColor = UiTheme.TextPrimary,
                Location = new Point(24, 92),
                Size = new Size(472, 48),
                TextAlign = ContentAlignment.MiddleCenter
            };

            _txtAnswer = new ModernTextBox
            {
                Font = new Font("Consolas", 16f, FontStyle.Bold),
                Location = new Point(142, 150),
                Size = new Size(236, 40),
                TextAlign = HorizontalAlignment.Center,
                UseSystemPasswordChar = isPin
            };
            bool noTextChallenge = !isPin && string.Equals(ring.ChallengeType, "None", StringComparison.OrdinalIgnoreCase);
            if (noTextChallenge || (string.IsNullOrEmpty(_expectedAnswer) && !isPin && string.IsNullOrEmpty(ring.ChallengePrompt)))
            {
                _txtAnswer.Visible = false;
            }

            _lblError = new Label
            {
                Text = "",
                Font = UiTheme.FontSmallBold,
                ForeColor = Color.FromArgb(252, 165, 165),
                Location = new Point(24, 198),
                Size = new Size(472, 22),
                TextAlign = ContentAlignment.MiddleCenter
            };

            ModernButton btnDismiss = new ModernButton
            {
                Text = "Dismiss Alarm",
                Glyph = UiGlyph.Check,
                Tone = ButtonTone.Success,
                Location = ring.SnoozeMinutes > 0 ? new Point(108, 240) : new Point(172, 240),
                Size = new Size(176, 42),
                Font = UiTheme.FontSubTitle
            };
            btnDismiss.Click += delegate { TryDismiss(); };

            ModernButton btnSnooze = new ModernButton
            {
                Text = "Snooze (" + ring.SnoozeMinutes + "m)",
                Tone = ButtonTone.Secondary,
                Location = new Point(296, 240),
                Size = new Size(118, 42),
                Visible = ring.SnoozeMinutes > 0
            };
            btnSnooze.Click += delegate
            {
                IpcProtocol.SendRequest(new IpcRequest { Command = "SNOOZE", IntParam = ring.SnoozeMinutes }, 1500);
                _allowClose = true;
                Close();
            };

            BodyHost.Controls.AddRange(new Control[] { lblPrompt, _txtAnswer, _lblError, btnDismiss, btnSnooze });
            AcceptButton = btnDismiss;

            _uiTimer = new System.Windows.Forms.Timer { Interval = 500 };
            _uiTimer.Tick += delegate
            {
                _pulseFlip = !_pulseFlip;
                Color hdrCol = _pulseFlip ? Color.FromArgb(135, 24, 30) : UiTheme.DangerDark;
                _pulseHeader.BackColor = hdrCol;
                SetTitleBarColor(hdrCol);
                TimeSpan elapsed = DateTime.UtcNow - _openedUtc;
                _lblTimer.Text = string.Format("{0}% Speaker Volume Active  ·  Ringing: {1:00}:{2:00}", activeVol, (int)elapsed.TotalMinutes, elapsed.Seconds);
                _tickCounter++;
                if (_tickCounter % 6 == 0 && !Focused)
                {
                    try { TopMost = true; } catch { }
                }
            };
            _uiTimer.Start();
        }

        public void ForceCloseFromService()
        {
            _allowClose = true;
            Close();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_allowClose && (_ring == null || !_ring.IsTest) && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                if (_lblError != null)
                {
                    _lblError.Text = "Complete the challenge or click Snooze to stop the alarm.";
                }
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ThreadPool.QueueUserWorkItem(delegate { DisplayWakeManager.WakeMonitors(false, false); });
            try
            {
                NativeMethods.FLASHWINFO fw = new NativeMethods.FLASHWINFO
                {
                    cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(NativeMethods.FLASHWINFO)),
                    hwnd = Handle,
                    dwFlags = NativeMethods.FLASHW_ALL | NativeMethods.FLASHW_TIMERNOFG,
                    uCount = 0,
                    dwTimeout = 0
                };
                NativeMethods.FlashWindowEx(ref fw);
            }
            catch { }
            if (_txtAnswer != null && _txtAnswer.Visible)
            {
                _txtAnswer.Inner.Focus();
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (_uiTimer != null)
            {
                _uiTimer.Stop();
                _uiTimer.Dispose();
                _uiTimer = null;
            }
            if (_ringIcon != null) { try { _ringIcon.Dispose(); } catch { } _ringIcon = null; }
            base.OnFormClosed(e);
        }

        private void TryDismiss()
        {
            string entry = (_txtAnswer.Text ?? "").Trim();

            // Primary: Server-side challenge & PIN enforcement via Service IPC
            ServiceStatusResponse dismissResp = IpcProtocol.SendRequest(new IpcRequest
            {
                Command = "DISMISS",
                StringParam = entry
            }, 1500);

            if (dismissResp != null && dismissResp.Success)
            {
                _allowClose = true;
                Close();
                return;
            }

            if (dismissResp != null && !dismissResp.Success && dismissResp.Config != null && !string.IsNullOrEmpty(dismissResp.Error))
            {
                // Service explicitly rejected the answer / PIN or enforced cooldown
                RejectInput(dismissResp.Error);
                return;
            }

            // Offline fallback when UltimateAlarmService is stopped
            if (_isPinChallenge)
            {
                AlarmConfig diskCfg = new AlarmStore().LoadConfig();
                bool valid = diskCfg != null && SecurityHelper.VerifyPin(entry, diskCfg.DismissPinHash, diskCfg.DismissPinSalt);
                if (!valid)
                {
                    RejectInput("Incorrect Dismiss PIN. Try again.");
                    return;
                }
            }
            else if (!string.IsNullOrEmpty(_expectedAnswer))
            {
                if (!string.Equals(entry, _expectedAnswer, StringComparison.OrdinalIgnoreCase))
                {
                    RejectInput("Incorrect answer. Try again.");
                    return;
                }
            }

            _allowClose = true;
            Close();
        }

        private void RejectInput(string msg)
        {
            _lblError.Text = msg;
            _txtAnswer.SelectAll();
            _txtAnswer.Inner.Focus();
        }

        private static int NextSecureInt(int minInclusive, int maxExclusive)
        {
            int range = maxExclusive - minInclusive;
            if (range <= 1) return minInclusive;
            byte[] buf = new byte[4];
            using (System.Security.Cryptography.RNGCryptoServiceProvider rng = new System.Security.Cryptography.RNGCryptoServiceProvider())
            {
                rng.GetBytes(buf);
            }
            uint val = BitConverter.ToUInt32(buf, 0);
            return minInclusive + (int)(val % (uint)range);
        }

        private static string GenerateChallenge(string type, AlarmConfig cfg, out string prompt, out bool isPin)
        {
            isPin = false;
            if (string.Equals(type, "Pin", StringComparison.OrdinalIgnoreCase) &&
                cfg != null && !string.IsNullOrEmpty(cfg.DismissPinHash))
            {
                isPin = true;
                prompt = "Enter your configured Dismiss PIN:";
                return "";
            }
            if (string.Equals(type, "None", StringComparison.OrdinalIgnoreCase))
            {
                prompt = "Click Dismiss Alarm to stop the siren.";
                return "";
            }
            if (string.Equals(type, "TypeCode", StringComparison.OrdinalIgnoreCase))
            {
                const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
                char[] buf = new char[6];
                for (int i = 0; i < buf.Length; i++) buf[i] = chars[NextSecureInt(0, chars.Length)];
                string code = new string(buf);
                prompt = "Type this code to dismiss:   " + code;
                return code;
            }
            int a = NextSecureInt(14, 49);
            int b = NextSecureInt(12, 39);
            int c = NextSecureInt(3, 9);
            int ans = a + (b * c);
            prompt = string.Format("Solve to dismiss:   {0} + {1} x {2} = ?", a, b, c);
            return ans.ToString(CultureInfo.InvariantCulture);
        }
    }

    internal sealed class TimeVerificationDialog : DarkChromeForm
    {
        private sealed class TimeZoneEntry
        {
            public string Id;
            public string Display;
            public override string ToString() { return Display; }
        }

        public string SelectedTimeZoneId { get; private set; }
        public bool ConfirmedByUser { get; private set; }

        private readonly bool _isPromptAfterDriftOrFirstRun;
        private readonly List<TimeZoneEntry> _tzEntries = new List<TimeZoneEntry>();

        private ModernComboBox _cmbTimeZone;
        private Label _lblInternetClock;
        private Label _lblInternetDate;
        private Label _lblSyncStatus;
        private Label _lblPcCompare;
        private Label _lblDriftVerdict;
        private Label _lblFeedback;
        private ModernButton _btnRecheck;
        private ModernButton _btnSyncPc;
        private ModernButton _btnConfirm;
        private ModernButton _btnCancel;
        private System.Windows.Forms.Timer _clockTimer;
        private Icon _dialogIcon;
        private bool _recheckBusy;

        public TimeVerificationDialog(string currentTimeZoneId, bool isPromptAfterDriftOrFirstRun)
            : base(false, false, false, true)
        {
            _isPromptAfterDriftOrFirstRun = isPromptAfterDriftOrFirstRun;
            SelectedTimeZoneId = !string.IsNullOrEmpty(currentTimeZoneId)
                ? currentTimeZoneId
                : TimeZoneInfo.Local.Id;

            Text = "Verify Internet Time & Timezone";
            Size = new Size(600, 560);
            StartPosition = FormStartPosition.CenterParent;

            _dialogIcon = UiTheme.CreateAppIcon(false, 32);
            Icon = _dialogIcon;
            RefreshChromeIcon(_dialogIcon);

            BuildLayout();

            _clockTimer = new System.Windows.Forms.Timer { Interval = 500 };
            _clockTimer.Tick += delegate { RefreshLiveReadout(); };
            _clockTimer.Start();

            Shown += delegate
            {
                RefreshLiveReadout();
                // Always perform a fresh internet recheck when the dialog opens so the user verifies live internet time.
                StartAsyncRecheck();
            };
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (_clockTimer != null)
            {
                _clockTimer.Stop();
                _clockTimer.Dispose();
                _clockTimer = null;
            }
            if (_dialogIcon != null)
            {
                try { _dialogIcon.Dispose(); } catch { }
                _dialogIcon = null;
            }
            base.OnFormClosed(e);
        }

        private void BuildLayout()
        {
            Panel content = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.BgCanvas,
                Padding = new Padding(24, 12, 24, 16)
            };

            Label lblHead = new Label
            {
                Text = _isPromptAfterDriftOrFirstRun
                    ? "Confirm Internet Time & Timezone"
                    : "Internet Time & Timezone Verification",
                Font = UiTheme.FontTitle,
                ForeColor = UiTheme.TextPrimary,
                Location = new Point(24, 10),
                Size = new Size(540, 28)
            };

            Label lblSub = new Label
            {
                Text = "UltimateAlarm fetches real time directly from the internet instead of copying your PC's CMOS clock. Select your timezone, recheck the time, and confirm it is correct.",
                Font = UiTheme.FontSmall,
                ForeColor = UiTheme.TextSecondary,
                Location = new Point(24, 40),
                Size = new Size(544, 34)
            };

            // Step 1: Timezone selector
            Label lblTz = new Label
            {
                Text = "1. Select Your Timezone",
                Font = UiTheme.FontSubTitle,
                ForeColor = UiTheme.TextPrimary,
                Location = new Point(24, 84),
                AutoSize = true
            };

            _cmbTimeZone = new ModernComboBox
            {
                Location = new Point(24, 110),
                Size = new Size(544, 34)
            };

            List<TimeZoneInfo> allZones = new List<TimeZoneInfo>(TimeZoneInfo.GetSystemTimeZones());
            allZones.Sort(delegate(TimeZoneInfo a, TimeZoneInfo b)
            {
                int cmp = a.BaseUtcOffset.CompareTo(b.BaseUtcOffset);
                return cmp != 0 ? cmp : string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
            });

            int selectedIdx = 0;
            for (int i = 0; i < allZones.Count; i++)
            {
                TimeZoneEntry entry = new TimeZoneEntry
                {
                    Id = allZones[i].Id,
                    Display = allZones[i].DisplayName
                };
                _tzEntries.Add(entry);
                int idx = _cmbTimeZone.AddItem(entry);
                if (string.Equals(entry.Id, SelectedTimeZoneId, StringComparison.OrdinalIgnoreCase))
                {
                    selectedIdx = idx;
                }
            }
            if (_tzEntries.Count > 0)
            {
                _cmbTimeZone.SelectedIndex = selectedIdx;
            }
            _cmbTimeZone.SelectedIndexChanged += delegate
            {
                TimeZoneEntry sel = _cmbTimeZone.SelectedItem as TimeZoneEntry;
                if (sel != null)
                {
                    SelectedTimeZoneId = sel.Id;
                    RefreshLiveReadout();
                }
            };

            // Step 2: Live Internet Clock card
            CardPanel cardInternet = new CardPanel
            {
                Location = new Point(24, 158),
                Size = new Size(544, 128),
                Padding = new Padding(18, 12, 18, 12)
            };

            Label lblNetTitle = new Label
            {
                Text = "2. Live Internet Time (Selected Timezone)",
                Font = UiTheme.FontSmallBold,
                ForeColor = UiTheme.TextSecondary,
                Location = new Point(18, 12),
                AutoSize = true
            };

            _lblInternetClock = new Label
            {
                Text = "--:--:--",
                Font = UiTheme.FontClockHero,
                ForeColor = UiTheme.TextPrimary,
                Location = new Point(16, 36),
                Size = new Size(210, 42),
                UseMnemonic = false
            };

            _lblInternetDate = new Label
            {
                Text = "Checking internet time...",
                Font = UiTheme.FontSubTitle,
                ForeColor = UiTheme.TextSecondary,
                Location = new Point(226, 48),
                Size = new Size(300, 24),
                UseMnemonic = false
            };

            _lblSyncStatus = new Label
            {
                Text = "Contacting internet time servers (NTP / HTTPS)...",
                Font = UiTheme.FontSmall,
                ForeColor = UiTheme.AccentPrimary,
                Location = new Point(18, 92),
                Size = new Size(508, 22),
                AutoEllipsis = true,
                UseMnemonic = false
            };

            cardInternet.Controls.AddRange(new Control[] { lblNetTitle, _lblInternetClock, _lblInternetDate, _lblSyncStatus });

            // Step 3: PC CMOS clock comparison card
            CardPanel cardCompare = new CardPanel
            {
                Location = new Point(24, 298),
                Size = new Size(544, 88),
                Padding = new Padding(18, 12, 18, 12)
            };

            Label lblCmpTitle = new Label
            {
                Text = "3. PC Hardware / CMOS Clock Check",
                Font = UiTheme.FontSmallBold,
                ForeColor = UiTheme.TextSecondary,
                Location = new Point(18, 10),
                AutoSize = true
            };

            _lblPcCompare = new Label
            {
                Text = "PC Clock: --",
                Font = UiTheme.FontBody,
                ForeColor = UiTheme.TextPrimary,
                Location = new Point(18, 32),
                Size = new Size(508, 22),
                UseMnemonic = false
            };

            _lblDriftVerdict = new Label
            {
                Text = "Waiting for internet verification...",
                Font = UiTheme.FontSmallBold,
                ForeColor = UiTheme.TextMuted,
                Location = new Point(18, 56),
                Size = new Size(508, 22),
                AutoEllipsis = true,
                UseMnemonic = false
            };

            cardCompare.Controls.AddRange(new Control[] { lblCmpTitle, _lblPcCompare, _lblDriftVerdict });

            // Feedback line & confirmation question
            _lblFeedback = new Label
            {
                Text = "Verify that the live internet time above matches your real local time, then click Confirm.",
                Font = UiTheme.FontSmall,
                ForeColor = UiTheme.TextSecondary,
                Location = new Point(24, 398),
                Size = new Size(544, 34),
                UseMnemonic = false
            };

            // Action buttons
            _btnRecheck = new ModernButton
            {
                Text = "Recheck Internet Time",
                Tone = ButtonTone.Secondary,
                Location = new Point(24, 444),
                Size = new Size(176, 36)
            };
            _btnRecheck.Click += delegate { StartAsyncRecheck(); };

            _btnSyncPc = new ModernButton
            {
                Text = "Sync PC Clock",
                Tone = ButtonTone.Secondary,
                Location = new Point(208, 444),
                Size = new Size(134, 36)
            };
            _btnSyncPc.Click += delegate { SyncPcClockClicked(); };

            _btnCancel = new ModernButton
            {
                Text = "Later",
                Tone = ButtonTone.Ghost,
                Location = new Point(350, 444),
                Size = new Size(76, 36)
            };
            _btnCancel.Click += delegate
            {
                ConfirmedByUser = false;
                DialogResult = DialogResult.Cancel;
                Close();
            };

            _btnConfirm = new ModernButton
            {
                Text = "Confirm Time",
                Tone = ButtonTone.Primary,
                Location = new Point(432, 444),
                Size = new Size(136, 36)
            };
            _btnConfirm.Click += delegate { ConfirmClicked(); };

            content.Controls.AddRange(new Control[]
            {
                lblHead, lblSub, lblTz, _cmbTimeZone,
                cardInternet, cardCompare, _lblFeedback,
                _btnRecheck, _btnSyncPc, _btnCancel, _btnConfirm
            });

            BodyHost.Controls.Add(content);
            AcceptButton = _btnConfirm;
            CancelButton = _btnCancel;
        }

        private void StartAsyncRecheck()
        {
            if (_recheckBusy) return;
            _recheckBusy = true;
            _btnRecheck.Enabled = false;
            _btnRecheck.Text = "Rechecking...";
            _lblSyncStatus.Text = "Fetching fresh UTC time from internet (NTP / HTTPS)...";
            _lblSyncStatus.ForeColor = UiTheme.AccentPrimary;

            ThreadPool.QueueUserWorkItem(delegate
            {
                bool ok = false;
                string src = "";
                string err = "";

                // Ask service to sync first so both service and UI share the latest internet anchor.
                ServiceStatusResponse svcResp = IpcProtocol.SendRequest(new IpcRequest { Command = "SYNC_TIME" }, 4500);
                if (svcResp != null && svcResp.TimeSync != null && svcResp.TimeSync.IsInternetSynced)
                {
                    DateTime svcUtc;
                    DateTime svcLast;
                    if (DateTime.TryParseExact(svcResp.TimeSync.CurrentUtcIso, "yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out svcUtc))
                    {
                        DateTime.TryParseExact(svcResp.TimeSync.LastSyncUtcIso, "yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out svcLast);
                        TrustedClock.ApplyExternalAnchor(svcUtc, svcResp.TimeSync.SyncSource, svcLast);
                        ok = true;
                        src = svcResp.TimeSync.SyncSource;
                    }
                }

                // Also sync directly from UI if service was offline or failed.
                if (!ok)
                {
                    ok = TrustedClock.SyncFromInternet(3500, out src, out err);
                }

                try
                {
                    if (!IsDisposed && IsHandleCreated)
                    {
                        BeginInvoke((Action)delegate
                        {
                            _recheckBusy = false;
                            _btnRecheck.Enabled = true;
                            _btnRecheck.Text = "Recheck Internet Time";
                            if (ok)
                            {
                                _lblFeedback.Text = "Internet time rechecked successfully. Please confirm the time shown above matches your real local time.";
                                _lblFeedback.ForeColor = UiTheme.SuccessGreen;
                            }
                            else
                            {
                                _lblFeedback.Text = "Could not reach internet time servers (" + (string.IsNullOrEmpty(err) ? "offline" : err) + "). Connect to the internet and click Recheck.";
                                _lblFeedback.ForeColor = UiTheme.DangerRed;
                            }
                            RefreshLiveReadout();
                        });
                    }
                }
                catch { }
            });
        }

        private void RefreshLiveReadout()
        {
            TimeZoneInfo tz = TrustedClock.ResolveTimeZone(SelectedTimeZoneId);
            bool synced = TrustedClock.IsInternetSynced;
            DateTime pcNow = DateTime.Now;

            _lblPcCompare.Text = string.Format(
                CultureInfo.InvariantCulture,
                "PC Clock: {0:HH:mm:ss}   ({0:ddd, MMM dd, yyyy})",
                pcNow);

            if (synced)
            {
                DateTime internetNow = TrustedClock.GetNow(SelectedTimeZoneId);
                _lblInternetClock.Text = internetNow.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
                _lblInternetClock.ForeColor = UiTheme.TextPrimary;
                _lblInternetDate.Text = internetNow.ToString("dddd, MMM dd, yyyy", CultureInfo.InvariantCulture);
                _lblSyncStatus.Text = "Verified via " + TrustedClock.SyncSource + "  ·  " + tz.Id;
                _lblSyncStatus.ForeColor = UiTheme.SuccessGreen;

                double drift = (internetNow - pcNow).TotalSeconds;
                if (Math.Abs(drift) >= 60.0)
                {
                    _lblDriftVerdict.Text = "PC clock is WRONG (" + TrustedClock.FormatDriftHuman(drift) + ") — Alarm is using Internet Time!";
                    _lblDriftVerdict.ForeColor = UiTheme.WarnAmber;
                }
                else if (Math.Abs(drift) >= 5.0)
                {
                    _lblDriftVerdict.Text = "Minor PC clock drift (" + TrustedClock.FormatDriftHuman(drift) + ") — Alarm uses Internet Time.";
                    _lblDriftVerdict.ForeColor = UiTheme.TextSecondary;
                }
                else
                {
                    _lblDriftVerdict.Text = "PC clock matches verified internet time.";
                    _lblDriftVerdict.ForeColor = UiTheme.SuccessGreen;
                }
                _btnConfirm.Enabled = true;
            }
            else
            {
                _lblInternetClock.Text = "OFFLINE";
                _lblInternetClock.ForeColor = UiTheme.DangerRed;
                _lblInternetDate.Text = "Not verified yet";
                _lblSyncStatus.Text = _recheckBusy
                    ? "Contacting internet time servers (NTP / HTTPS)..."
                    : ("Unable to sync internet time: " + (string.IsNullOrEmpty(TrustedClock.LastError) ? "No internet connection" : TrustedClock.LastError));
                _lblSyncStatus.ForeColor = _recheckBusy ? UiTheme.AccentPrimary : UiTheme.DangerRed;
                _lblDriftVerdict.Text = TrustedClock.IsPcClockLikelyDeadCmos()
                    ? "PC CMOS clock looks invalid! Connect to internet and click Recheck."
                    : "PC clock cannot be verified until internet time is fetched.";
                _lblDriftVerdict.ForeColor = UiTheme.WarnAmber;
            }
        }

        private void SyncPcClockClicked()
        {
            if (!TrustedClock.IsInternetSynced)
            {
                _lblFeedback.Text = "Recheck internet time first before syncing the Windows PC clock.";
                _lblFeedback.ForeColor = UiTheme.WarnAmber;
                return;
            }

            ServiceStatusResponse resp = IpcProtocol.SendRequest(new IpcRequest { Command = "SYNC_PC_CLOCK" }, 3000);
            if (resp != null && resp.Success)
            {
                _lblFeedback.Text = "Windows PC system clock updated to verified internet time!";
                _lblFeedback.ForeColor = UiTheme.SuccessGreen;
                RefreshLiveReadout();
                return;
            }

            string err;
            if (TrustedClock.TrySyncWindowsClock(out err))
            {
                _lblFeedback.Text = "Windows PC system clock updated to verified internet time!";
                _lblFeedback.ForeColor = UiTheme.SuccessGreen;
                RefreshLiveReadout();
            }
            else
            {
                string msg = (resp != null && !string.IsNullOrEmpty(resp.Error)) ? resp.Error : err;
                _lblFeedback.Text = "Could not update Windows PC clock (" + msg + "). The alarm still uses Internet Time safely.";
                _lblFeedback.ForeColor = UiTheme.WarnAmber;
            }
        }

        private void ConfirmClicked()
        {
            if (!TrustedClock.IsInternetSynced)
            {
                DialogResult warn = MessageBox.Show(
                    this,
                    "Internet time has not been verified yet. UltimateAlarm will NOT trust a wrong PC clock until internet time is reached.\r\n\r\nSave your selected timezone anyway?",
                    "Internet Time Not Verified",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning);
                if (warn != DialogResult.Yes)
                {
                    return;
                }
            }

            TimeZoneEntry sel = _cmbTimeZone.SelectedItem as TimeZoneEntry;
            if (sel != null)
            {
                SelectedTimeZoneId = sel.Id;
            }
            ConfirmedByUser = TrustedClock.IsInternetSynced;
            DialogResult = DialogResult.OK;
            Close();
        }
    }

    internal sealed class PinConfigDialog : DarkChromeForm
    {
        public string CurrentPin { get; private set; }
        public string NewPin { get; private set; }
        public bool ClearRequested { get; private set; }

        private readonly bool _hasExisting;
        private ModernTextBox _txtCurrent;
        private ModernTextBox _txtNew;
        private ModernTextBox _txtConfirm;
        private Label _lblError;
        private Icon _dlgIcon;

        public PinConfigDialog(bool hasExistingPin)
            : base(false, false, false, true)
        {
            _hasExisting = hasExistingPin;
            Text = hasExistingPin ? "Change Dismiss PIN" : "Set Dismiss PIN";
            Size = new Size(440, hasExistingPin ? 320 : 272);
            StartPosition = FormStartPosition.CenterParent;

            _dlgIcon = UiTheme.CreateAppIcon(false, 32);
            Icon = _dlgIcon;
            RefreshChromeIcon(_dlgIcon);

            BuildLayout();
        }

        private void BuildLayout()
        {
            Panel content = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiTheme.BgCanvas,
                Padding = new Padding(22, 12, 22, 12)
            };

            Label lblTitle = new Label
            {
                Text = _hasExisting ? "Update Dismiss PIN (PBKDF2-HMAC-SHA256)" : "Configure Dismiss PIN (PBKDF2-HMAC-SHA256)",
                Font = UiTheme.FontSubTitle,
                ForeColor = UiTheme.TextPrimary,
                Location = new Point(22, 10),
                AutoSize = true,
                UseMnemonic = false
            };
            content.Controls.Add(lblTitle);

            int y = 44;
            if (_hasExisting)
            {
                Label lCur = new Label { Text = "Current PIN", Font = UiTheme.FontBodyBold, ForeColor = UiTheme.TextSecondary, Location = new Point(22, y + 6), AutoSize = true };
                _txtCurrent = new ModernTextBox { Location = new Point(150, y), Size = new Size(254, 32), UseSystemPasswordChar = true };
                content.Controls.AddRange(new Control[] { lCur, _txtCurrent });
                y += 44;
            }

            Label lNew = new Label { Text = "New PIN (4-32)", Font = UiTheme.FontBodyBold, ForeColor = UiTheme.TextSecondary, Location = new Point(22, y + 6), AutoSize = true };
            _txtNew = new ModernTextBox { Location = new Point(150, y), Size = new Size(254, 32), UseSystemPasswordChar = true };
            content.Controls.AddRange(new Control[] { lNew, _txtNew });
            y += 44;

            Label lConf = new Label { Text = "Confirm PIN", Font = UiTheme.FontBodyBold, ForeColor = UiTheme.TextSecondary, Location = new Point(22, y + 6), AutoSize = true };
            _txtConfirm = new ModernTextBox { Location = new Point(150, y), Size = new Size(254, 32), UseSystemPasswordChar = true };
            content.Controls.AddRange(new Control[] { lConf, _txtConfirm });
            y += 40;

            _lblError = new Label { Text = "", Font = UiTheme.FontSmallBold, ForeColor = UiTheme.DangerRed, Location = new Point(22, y), Size = new Size(382, 20) };
            content.Controls.Add(_lblError);
            y += 28;

            ModernButton btnSave = new ModernButton { Text = "Save PIN", Glyph = UiGlyph.Check, Tone = ButtonTone.Primary, Size = new Size(116, 34), Location = new Point(288, y) };
            btnSave.Click += delegate { SaveClicked(); };
            content.Controls.Add(btnSave);

            if (_hasExisting)
            {
                ModernButton btnClear = new ModernButton { Text = "Clear PIN", Tone = ButtonTone.DangerGhost, Size = new Size(96, 34), Location = new Point(22, y) };
                btnClear.Click += delegate
                {
                    CurrentPin = _txtCurrent != null ? (_txtCurrent.Text ?? "").Trim() : "";
                    NewPin = "";
                    ClearRequested = true;
                    DialogResult = DialogResult.OK;
                    Close();
                };
                content.Controls.Add(btnClear);
            }

            ModernButton btnCancel = new ModernButton { Text = "Cancel", Tone = ButtonTone.Secondary, Size = new Size(90, 34), Location = new Point(190, y) };
            btnCancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            content.Controls.Add(btnCancel);

            AcceptButton = btnSave;
            CancelButton = btnCancel;
            BodyHost.Controls.Add(content);
        }

        private void SaveClicked()
        {
            string p1 = (_txtNew.Text ?? "").Trim();
            string p2 = (_txtConfirm.Text ?? "").Trim();
            if (p1.Length < 4 || p1.Length > 32)
            {
                _lblError.Text = "PIN must be 4 to 32 characters.";
                return;
            }
            if (!string.Equals(p1, p2, StringComparison.Ordinal))
            {
                _lblError.Text = "PIN confirmation does not match.";
                return;
            }
            CurrentPin = _txtCurrent != null ? (_txtCurrent.Text ?? "").Trim() : "";
            NewPin = p1;
            ClearRequested = false;
            DialogResult = DialogResult.OK;
            Close();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (_dlgIcon != null) { try { _dlgIcon.Dispose(); } catch { } _dlgIcon = null; }
            base.OnFormClosed(e);
        }
    }
}
