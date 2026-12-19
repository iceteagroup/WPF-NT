// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;

namespace System.Windows.Controls
{
    // The UI Automation peers of the media controls (System.Windows.Automation.Peers below).

    public partial class MediaPlayerView
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new MediaPlayerViewAutomationPeer(this);
    }

    internal sealed partial class MediaButton
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new MediaButtonAutomationPeer(this);
    }

    internal sealed partial class MediaSlider
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new MediaSliderAutomationPeer(this);
    }
}

namespace System.Windows.Automation.Peers
{
    /// <summary>
    /// A <see cref="MediaPlayerView"/>: a group named by its title (or "Media player") whose Toggle pattern plays and
    /// pauses; its children are the transport buttons (Invoke; play/pause, mute and full screen also Toggle), the seek
    /// bar and the volume (sliders with RangeValue).
    /// </summary>
    public sealed class MediaPlayerViewAutomationPeer : ModernAutomationPeer, IToggleProvider
    {
        public MediaPlayerViewAutomationPeer(MediaPlayerView owner)
            : base(owner, AutomationControlType.Group)
        {
        }

        private MediaPlayerView Player => (MediaPlayerView)Owner;

        internal override string DefaultName => string.IsNullOrEmpty(Player.Title) ? Controls.Modern.ControlText.Get("MediaPlayerViewDefaultAccessibleText", null) : Player.Title;

        internal override string DefaultHelpText => Player.Subtitle;

        internal override string DefaultItemStatus => Player.State switch
        {
            MediaPlayerViewState.Failed => Player.Text(nameof(Player.ErrorText)),
            MediaPlayerViewState.Loading => Player.Text(nameof(Player.LoadingText)),
            _ => null,
        };

        internal override object GetOwnPattern(PatternInterface patternInterface) => patternInterface == PatternInterface.Toggle ? this : null;

        ToggleState IToggleProvider.ToggleState => Player.IsPlaying ? ToggleState.On : ToggleState.Off;

        void IToggleProvider.Toggle()
        {
            if (!IsEnabled())
            {
                throw new ElementNotEnabledException();
            }

            Player.TogglePlayPause();
        }

        /// <summary>Raises the ToggleState change of a player whose peer exists.</summary>
        internal static void NotifyPlayingChanged(MediaPlayerView player, bool playing)
        {
            if (FromElement(player) is MediaPlayerViewAutomationPeer peer)
            {
                peer.RaisePropertyChangedEvent(TogglePatternIdentifiers.ToggleStateProperty,
                    playing ? ToggleState.Off : ToggleState.On, playing ? ToggleState.On : ToggleState.Off);
            }
        }
    }

    /// <summary>A transport button of a <see cref="MediaPlayerView"/>: Invoke, and Toggle for play/pause, mute and full screen.</summary>
    public sealed class MediaButtonAutomationPeer : ModernAutomationPeer, IInvokeProvider, IToggleProvider
    {
        internal MediaButtonAutomationPeer(FrameworkElement owner)
            : base(owner, AutomationControlType.Button)
        {
        }

        private MediaButton Button => (MediaButton)Owner;

        internal override string DefaultName => Button.Kind is MediaButtonKind.Text ? $"{Button.AccessibleName}: {Button.Label}" : Button.AccessibleName;

        internal override object GetOwnPattern(PatternInterface patternInterface) => patternInterface switch
        {
            PatternInterface.Invoke => this,
            PatternInterface.Toggle when Button.Toggled is not null => this,
            _ => null,
        };

        protected override bool IsOffscreenCore() => Button.Visibility != Visibility.Visible || base.IsOffscreenCore();

        void IInvokeProvider.Invoke()
        {
            if (!IsEnabled())
            {
                throw new ElementNotEnabledException();
            }

            Button.Activate();
        }

        ToggleState IToggleProvider.ToggleState => Button.Toggled?.Invoke() == true ? ToggleState.On : ToggleState.Off;

        void IToggleProvider.Toggle() => ((IInvokeProvider)this).Invoke();
    }

    /// <summary>The seek bar or the volume of a <see cref="MediaPlayerView"/>: a slider with RangeValue (seconds, or 0 to 1).</summary>
    public sealed class MediaSliderAutomationPeer : ModernAutomationPeer, IRangeValueProvider
    {
        internal MediaSliderAutomationPeer(FrameworkElement owner)
            : base(owner, AutomationControlType.Slider)
        {
        }

        private MediaSlider Slider => (MediaSlider)Owner;

        internal override string DefaultName => Slider.AccessibleName;

        internal override string DefaultItemStatus => Slider.ValueText?.Invoke();

        internal override object GetOwnPattern(PatternInterface patternInterface) => patternInterface == PatternInterface.RangeValue ? this : null;

        protected override bool IsOffscreenCore() => Slider.Visibility != Visibility.Visible || base.IsOffscreenCore();

        public double Value => Slider.Value;

        public bool IsReadOnly => !Slider.IsEnabled || Slider.Maximum <= 0;

        public double Maximum => Slider.Maximum;

        public double Minimum => 0;

        public double LargeChange => Slider.LargeChange;

        public double SmallChange => Slider.SmallChange;

        public void SetValue(double value)
        {
            if (!IsEnabled())
            {
                throw new ElementNotEnabledException();
            }

            if (value < Minimum || value > Maximum)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            Slider.SetByUser(value);
        }
    }
}
