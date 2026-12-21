using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using System;

namespace Playnite.UI.Views
{
    /// <summary>
    /// Upstream's FadeImage: a new image fades in over the old one (0.5 s) instead of replacing it at once.
    /// With <see cref="SourceUpdateDelay"/>, the change waits until the source has stayed the same that long,
    /// so scrolling through games doesn't flash every background (fullscreen: 300 ms, as upstream).
    /// </summary>
    public class FadeImage : Panel
    {
        public static readonly StyledProperty<IImage> SourceProperty = AvaloniaProperty.Register<FadeImage, IImage>(nameof(Source));
        public static readonly StyledProperty<Stretch> StretchProperty = AvaloniaProperty.Register<FadeImage, Stretch>(nameof(Stretch), Stretch.UniformToFill);

        public static readonly TimeSpan FadeDuration = TimeSpan.FromMilliseconds(500);

        private readonly Image[] layers = new Image[2];
        private int front;
        private int version;
        private IImage shown;

        public FadeImage()
        {
            IsHitTestVisible = false;
            for (var i = 0; i < layers.Length; i++)
            {
                layers[i] = new Image
                {
                    Opacity = 0,
                    Transitions = new Transitions { new DoubleTransition { Property = OpacityProperty, Duration = FadeDuration } }
                };
                layers[i].Bind(Image.StretchProperty, this.GetObservable(StretchProperty));
                Children.Add(layers[i]);
            }
        }

        public IImage Source
        {
            get => GetValue(SourceProperty);
            set => SetValue(SourceProperty, value);
        }

        public Stretch Stretch
        {
            get => GetValue(StretchProperty);
            set => SetValue(StretchProperty, value);
        }

        /// <summary>Milliseconds the source must stay unchanged before it's shown; 0 shows it at once.</summary>
        public int SourceUpdateDelay { get; set; }

        /// <summary>The image showing (or fading in) now.</summary>
        public IImage Shown => shown;

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property != SourceProperty)
            {
                return;
            }

            var current = ++version;
            if (SourceUpdateDelay > 0 && shown != null)
            {
                // Shown only if no newer source arrived meanwhile.
                _ = System.Threading.Tasks.Task.Delay(SourceUpdateDelay).ContinueWith(_ => Dispatcher.UIThread.Post(() =>
                {
                    if (current == version)
                    {
                        Show(Source);
                    }
                }));
            }
            else
            {
                // The first image (nothing to fade from yet) shows without waiting.
                Show(Source);
            }
        }

        private void Show(IImage source)
        {
            if (ReferenceEquals(shown, source))
            {
                return;
            }

            // The old image fades out as the new one fades in on the other layer.
            layers[front].Opacity = 0;
            shown = source;
            if (source == null)
            {
                return;
            }

            front = 1 - front;
            layers[front].Source = source;
            layers[front].Opacity = 1;
        }
    }
}
