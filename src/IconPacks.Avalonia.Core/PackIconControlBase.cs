using System;
using System.Threading;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;

namespace IconPacks.Avalonia.Core
{
    /// <summary>
    /// Class PackIconControlBase which is the base class for any PackIcon control.
    /// </summary>
    /// <remarks>
    /// The icon draws its geometry itself and has no template, so an icon is one control (FORK.md).
    /// </remarks>
    public abstract class PackIconControlBase : PackIconBase
    {
        // The turn of a spinning icon, which the spin animates
        private static readonly StyledProperty<double> SpinAngleProperty
            = AvaloniaProperty.Register<PackIconControlBase, double>("SpinAngle");

        private CancellationTokenSource spinCancelTokenSource;
        private Pen borderPen;

        static PackIconControlBase()
        {
            // PathIcon already redraws on Data
            AffectsRender<PackIconControlBase>(
                ForegroundProperty,
                BackgroundProperty,
                BorderBrushProperty,
                BorderThicknessProperty,
                CornerRadiusProperty,
                PaddingProperty,
                FlipProperty,
                RotationAngleProperty,
                SpinAngleProperty);
            AffectsMeasure<PackIconControlBase>(DataProperty, PaddingProperty, BorderThicknessProperty);
        }

        private bool CanSpin()
        {
            return this.Spin
                   && this.IsVisible
                   && this.SpinDuration > 0
                   && this.Opacity > 0
                   && this.SpinEasingFunction != null
                   && this.IsAttachedToVisualTree();
        }

        /// <summary>
        /// Sizes the icon as the old template's Border and Viewbox did, padding and border included.
        /// </summary>
        protected override Size MeasureOverride(Size availableSize)
        {
            var layoutScale = LayoutHelper.GetLayoutScale(this);
            var chrome = this.Snap(this.BorderThickness, layoutScale) + this.Snap(this.Padding, layoutScale);
            var natural = this.Data?.Bounds.Size ?? default;
            if (natural.Width <= 0 || natural.Height <= 0)
            {
                return new Size().Inflate(chrome);
            }

            var box = this.RoundUpGeometrySize(natural, layoutScale);
            return Stretch.Uniform.CalculateSize(availableSize.Deflate(chrome), box).Inflate(chrome);
        }

        /// <summary>
        /// Draws what the old template's Border, Viewbox and Path drew, to the pixel (FORK.md).
        /// </summary>
        public override void Render(DrawingContext context)
        {
            var layoutScale = LayoutHelper.GetLayoutScale(this);
            var bounds = new Rect(this.Bounds.Size);
            var borderThickness = this.Snap(this.BorderThickness, layoutScale);
            this.DrawBackgroundAndBorder(context, bounds, borderThickness);

            var content = bounds.Deflate(borderThickness + this.Snap(this.Padding, layoutScale));
            var radius = this.CornerRadius;
            if (!this.ClipToBounds || radius == default)
            {
                this.DrawGeometry(context, content, layoutScale);
                return;
            }

            // The old template's Border cut the geometry to its rounded corners
            using (context.PushClip(new RoundedRect(bounds, radius)))
            {
                this.DrawGeometry(context, content, layoutScale);
            }
        }

        // The Path stretched the geometry into its box, and the Viewbox fitted, centred and cut that box
        private void DrawGeometry(DrawingContext context, Rect content, double layoutScale)
        {
            var data = this.Data;
            var foreground = this.Foreground;
            if (data is null || foreground is null)
            {
                return;
            }

            var natural = data.Bounds;
            if (content.Width <= 0 || content.Height <= 0 || natural.Width <= 0 || natural.Height <= 0)
            {
                return;
            }

            var box = this.RoundUpGeometrySize(natural.Size, layoutScale);
            var stretch = Stretch.Uniform.CalculateScaling(box, natural.Size).X;
            var scale = Stretch.Uniform.CalculateScaling(content.Size, box).X;
            var left = (content.Width - (box.Width * scale)) / 2;
            var top = (content.Height - (box.Height * scale)) / 2;
            if (this.UseLayoutRounding)
            {
                left = LayoutHelper.RoundLayoutValue(left, layoutScale);
                top = LayoutHelper.RoundLayoutValue(top, layoutScale);
            }

            var fitted = new Rect(content.X + left, content.Y + top, box.Width * scale, box.Height * scale);
            var transform = Matrix.CreateTranslation(-natural.X, -natural.Y)
                            * Matrix.CreateScale(stretch * scale, stretch * scale)
                            * Matrix.CreateTranslation(fitted.X, fitted.Y);
            // The Viewbox cut what stood out of it, at the nearest whole pixels, a half going up
            var cut = new Rect(
                fitted.TopLeft,
                new Point(
                    Math.Floor((fitted.Right * layoutScale) + 0.5) / layoutScale,
                    Math.Floor((fitted.Bottom * layoutScale) + 0.5) / layoutScale));
            var flip = this.Flip;
            var angle = this.RotationAngle + this.GetValue(SpinAngleProperty);
            var flipAndTurn = Matrix.Identity;
            if (flip != PackIconFlipOrientation.Normal || angle != 0)
            {
                var flipX = flip is PackIconFlipOrientation.Horizontal or PackIconFlipOrientation.Both ? -1 : 1;
                var flipY = flip is PackIconFlipOrientation.Vertical or PackIconFlipOrientation.Both ? -1 : 1;
                var middle = content.Center;
                flipAndTurn = Matrix.CreateTranslation(-middle.X, -middle.Y)
                              * Matrix.CreateScale(flipX, flipY)
                              * Matrix.CreateRotation(Matrix.ToRadians(angle))
                              * Matrix.CreateTranslation(middle.X, middle.Y);
            }

            using (context.PushTransform(flipAndTurn))
            using (context.PushClip(cut))
            using (context.PushTransform(transform))
            {
                context.DrawGeometry(foreground, null, data);
            }
        }

        private Thickness Snap(Thickness thickness, double layoutScale)
        {
            return this.UseLayoutRounding ? LayoutHelper.RoundLayoutThickness(thickness, layoutScale) : thickness;
        }

        // The old template's Viewbox measured the geometry at its size rounded up to whole pixels
        private Size RoundUpGeometrySize(Size natural, double layoutScale)
        {
            return this.UseLayoutRounding ? LayoutHelper.RoundLayoutSizeUp(natural, layoutScale) : natural;
        }

        // As Border draws them, background to the middle of the border; a border of several thicknesses has square corners
        private void DrawBackgroundAndBorder(DrawingContext context, Rect bounds, Thickness borderThickness)
        {
            var background = this.Background;
            var borderBrush = borderThickness == default ? null : this.BorderBrush;
            if (background is null && borderBrush is null)
            {
                return;
            }

            if (borderThickness.IsUniform)
            {
                var half = borderThickness.Left / 2;
                var radius = this.CornerRadius;
                var middle = new RoundedRect(
                    bounds.Deflate(half),
                    Math.Max(0, radius.TopLeft - half),
                    Math.Max(0, radius.TopRight - half),
                    Math.Max(0, radius.BottomRight - half),
                    Math.Max(0, radius.BottomLeft - half));
                var pen = borderBrush is null ? null : this.UpdateBorderPen(borderBrush, borderThickness.Left);
                context.DrawRectangle(background, pen, middle);
                return;
            }

            if (background is not null)
            {
                context.FillRectangle(background, bounds.Deflate(borderThickness * 0.5));
            }

            if (borderBrush is not null)
            {
                var inner = bounds.Deflate(borderThickness);
                context.FillRectangle(borderBrush, new Rect(bounds.X, bounds.Y, bounds.Width, borderThickness.Top));
                context.FillRectangle(borderBrush, new Rect(bounds.X, bounds.Bottom - borderThickness.Bottom, bounds.Width, borderThickness.Bottom));
                context.FillRectangle(borderBrush, new Rect(bounds.X, inner.Y, borderThickness.Left, inner.Height));
                context.FillRectangle(borderBrush, new Rect(inner.Right, inner.Y, borderThickness.Right, inner.Height));
            }
        }

        private Pen UpdateBorderPen(IBrush brush, double thickness)
        {
            this.borderPen ??= new Pen();
            this.borderPen.Brush = brush;
            this.borderPen.Thickness = thickness;
            return this.borderPen;
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);

            if (change.Property == SpinDurationProperty
                || change.Property == SpinEasingFunctionProperty
                || change.Property == SpinAutoReverseProperty)
            {
                this.UpdateSpinAnimation(restart: true);
            }
            else if (change.Property == SpinProperty
                     || change.Property == IsVisibleProperty
                     || change.Property == OpacityProperty)
            {
                this.UpdateSpinAnimation(restart: false);
            }
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            this.UpdateSpinAnimation(restart: false);
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            // Avalonia ends an animation whose control leaves the tree; attaching again starts a new spin
            this.StopSpinAnimation();
        }

        /// <summary>
        /// Identifies the Flip dependency property.
        /// </summary>
        public static readonly StyledProperty<PackIconFlipOrientation> FlipProperty
            = AvaloniaProperty.Register<PackIconControlBase, PackIconFlipOrientation>(nameof(Flip));

        /// <summary>
        /// Gets or sets the flip orientation.
        /// </summary>
        public PackIconFlipOrientation Flip
        {
            get { return this.GetValue(FlipProperty); }
            set { this.SetValue(FlipProperty, value); }
        }

        /// <summary>
        /// Identifies the RotationAngle dependency property.
        /// </summary>
        public static readonly StyledProperty<double> RotationAngleProperty
            = AvaloniaProperty.Register<PackIconControlBase, double>(
                nameof(RotationAngle),
                0d,
                false,
                BindingMode.OneWay,
                null,
                (_, value) =>
                {
                    if (value < 0)
                    {
                        return 0d;
                    }

                    return value > 360 ? 360d : value;
                });

        /// <summary>
        /// Gets or sets the rotation (angle).
        /// </summary>
        /// <value>The rotation.</value>
        public double RotationAngle
        {
            get { return this.GetValue(RotationAngleProperty); }
            set { this.SetValue(RotationAngleProperty, value); }
        }

        /// <summary>
        /// Identifies the Spin dependency property.
        /// </summary>
        public static readonly StyledProperty<bool> SpinProperty
            = AvaloniaProperty.Register<PackIconControlBase, bool>(nameof(Spin));

        /// <summary>
        /// Gets or sets a value indicating whether the inner icon is spinning.
        /// </summary>
        /// <value><c>true</c> if spin; otherwise, <c>false</c>.</value>
        public bool Spin
        {
            get { return this.GetValue(SpinProperty); }
            set { this.SetValue(SpinProperty, value); }
        }

        // Spins only while attached, so the animation clock never holds an icon that isn't shown
        private void UpdateSpinAnimation(bool restart)
        {
            var canSpin = this.CanSpin();
            if (this.spinCancelTokenSource is not null && (restart || !canSpin))
            {
                this.StopSpinAnimation();
            }

            if (canSpin && this.spinCancelTokenSource is null)
            {
                this.BeginSpinAnimation();
            }
        }

        private void BeginSpinAnimation()
        {
            var animation = new Animation
            {
                Duration = TimeSpan.FromSeconds(this.SpinDuration),
                Easing = this.SpinEasingFunction,
                IterationCount = IterationCount.Infinite,
                PlaybackDirection = this.SpinAutoReverse ? PlaybackDirection.Alternate : PlaybackDirection.Normal,
                Children =
                {
                    new KeyFrame()
                    {
                        Cue = new Cue(0),
                        Setters = { new Setter(SpinAngleProperty, 0d) }
                    },
                    new KeyFrame()
                    {
                        Cue = new Cue(1),
                        Setters = { new Setter(SpinAngleProperty, 360d) }
                    }
                }
            };

            this.spinCancelTokenSource = new CancellationTokenSource();
            // RunAsync faults a looping animation's task at once yet runs it; reading the fault marks it observed
            _ = animation.RunAsync(this, this.spinCancelTokenSource.Token).Exception;
        }

        private void StopSpinAnimation()
        {
            this.spinCancelTokenSource?.Cancel();
            this.spinCancelTokenSource?.Dispose();
            this.spinCancelTokenSource = null;
        }

        /// <summary>
        /// Identifies the SpinDuration dependency property.
        /// </summary>
        public static readonly StyledProperty<double> SpinDurationProperty
            = AvaloniaProperty.Register<PackIconControlBase, double>(
                nameof(SpinDuration),
                1d,
                false,
                BindingMode.OneWay,
                null,
                (iconPack, value) => value < 0 ? 0d : value);

        /// <summary>
        /// Gets or sets the duration of the spinning animation (in seconds). This will also restart the spin animation.
        /// </summary>
        /// <value>The duration of the spin in seconds.</value>
        public double SpinDuration
        {
            get { return this.GetValue(SpinDurationProperty); }
            set { this.SetValue(SpinDurationProperty, value); }
        }

        /// <summary>
        /// Identifies the SpinEasingFunction dependency property.
        /// </summary>
        public static readonly StyledProperty<Easing> SpinEasingFunctionProperty
            = AvaloniaProperty.Register<PackIconControlBase, Easing>(
                nameof(SpinEasingFunction),
                new LinearEasing());

        /// <summary>
        /// Gets or sets the EasingFunction of the spinning animation. This will also restart the spin animation.
        /// </summary>
        /// <value>The spin easing function.</value>
        public Easing SpinEasingFunction
        {
            get { return this.GetValue(SpinEasingFunctionProperty); }
            set { this.SetValue(SpinEasingFunctionProperty, value); }
        }

        public static readonly StyledProperty<bool> SpinAutoReverseProperty
            = AvaloniaProperty.Register<PackIconControlBase, bool>(nameof(SpinAutoReverse));

        /// <summary>
        /// Gets or sets the AutoReverse of the spinning animation. This will also restart the spin animation.
        /// </summary>
        /// <value><c>true</c> if [spin automatic reverse]; otherwise, <c>false</c>.</value>
        public bool SpinAutoReverse
        {
            get { return this.GetValue(SpinAutoReverseProperty); }
            set { this.SetValue(SpinAutoReverseProperty, value); }
        }
    }
}