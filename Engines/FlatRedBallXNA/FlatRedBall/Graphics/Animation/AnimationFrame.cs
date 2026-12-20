using System;
using System.Collections.Generic;
using System.Text;


using Texture2D = Microsoft.Xna.Framework.Graphics.Texture2D;
using System.Xml;
using System.Xml.Serialization;
using FlatRedBall.Instructions;
using FlatRedBall.Content.Math.Geometry;
using FlatRedBall.IO;
using Microsoft.Xna.Framework;

namespace FlatRedBall.Graphics.Animation
{
    /// <summary>
    /// Stores information about one frame in a texture-flipping animation.
    /// </summary>
    /// <remarks>
    /// Includes
    /// information about which Texture2D to show, whether the Texture2D should be flipped,
    /// the length of time to show the Texture2D for, texture coordinates (for sprite sheets), and
    /// relative positioning.
    /// </remarks>
    public class AnimationFrame :  IEquatable<AnimationFrame>
    {
        #region Fields

        /// <summary>
        /// Empty AnimationFrame.
        /// </summary>
        public static AnimationFrame Empty;

        /// <summary>
        /// The texture that the AnimationFrame will show.
        /// </summary>
        [XmlIgnore]
        public Texture2D Texture;

        /// <summary>
        /// Whether the texture should be flipped horizontally.
        /// </summary>
        public bool FlipHorizontal;

        /// <summary>
        /// Whether the texture should be flipped on the vertidally.
        /// </summary>
        public bool FlipVertical;

        /// <summary>
        /// Whether the texture should be flipped diagonally (mirrored about the line running from
        /// the top-left to the bottom-right). Combines with FlipHorizontal/FlipVertical to produce
        /// all 8 orientations of a square.
        /// </summary>
        public bool FlipDiagonal;

        /// <summary>
        /// Used in XML Serialization of AnimationChains - this should
        /// not explicitly be set by the user.
        /// </summary>
        public string TextureName;

        /// <summary>
        /// The amount of time in seconds the AnimationFrame should be shown for.
        /// </summary>
        public float FrameLength;

        /// <summary>
        /// The left coordinate in texture coordinates of the AnimationFrame.  Default is 0. 
        /// This value is in texture coordinates, not pixels. A value of 1 represents the right-side
        /// of the texture.
        /// </summary>
        public float LeftCoordinate;

        /// <summary>
        /// The right coordinate in texture coordinates of the AnimationFrame.  Default is 1.
        /// This value is in texture coordinates, not pixels. A value of 1 represents the right-side
        /// of the texture.
        /// </summary>
        public float RightCoordinate = 1;

        /// <summary>
        /// The top coordinate in texture coordinates of the AnimationFrame.  Default is 0.
        /// This value is in texture coordinates, not pixels. A value of 1 represents the bottom
        /// of the texture;
        /// </summary>
        public float TopCoordinate;

        /// <summary>
        /// The bottom coordinate in texture coordinates of the AnimationFrame.  Default is 1.
        /// This value is in texture coordinates, not pixels. A value of 1 represents the bottom
        /// of the texture;
        /// </summary>
        public float BottomCoordinate = 1;

        /// <summary>
        /// The relative X position of the object that is using this AnimationFrame.  This
        /// is only applied if the IAnimationChainAnimatable's UseAnimationRelativePosition is
        /// set to true.
        /// </summary>
        public float RelativeX;

        /// <summary>
        /// The relative Y position of the object that is using this AnimationFrame.  This
        /// is only applied if the IAnimationChainAnimatable's UseAnimationRelativePosition is
        /// set to true.
        /// </summary>
        public float RelativeY;

        /// <summary>
        /// Horizontal multiplier on the Sprite's texture-derived size, around its center. 1 is unscaled; negative values
        /// mirror. Applied only to Sprites whose TextureScale is greater than 0. Does not resize the frame's shapes.
        /// </summary>
        public float ScaleX = 1;

        /// <summary>Vertical multiplier on the Sprite's texture-derived size. See <see cref="ScaleX"/>.</summary>
        public float ScaleY = 1;


        /// <summary>
        /// Shapes associated with this animation. This may be null, or it may contain any number of shapes which can be used
        /// for collision.
        /// </summary>
        public ShapeCollectionSave ShapeCollectionSave;

        /// <summary>
        /// Optional per-frame red tint channel in the 0 - 1 range. Loaded from the .achx file (stored there as 0 - 255).
        /// When non-null this is applied to the Sprite during animation playback; null means "unset".
        /// </summary>
        public float? Red;

        /// <summary>
        /// Optional per-frame green tint channel in the 0 - 1 range. Applied to the Sprite when non-null.
        /// </summary>
        public float? Green;

        /// <summary>
        /// Optional per-frame blue tint channel in the 0 - 1 range. Applied to the Sprite when non-null.
        /// </summary>
        public float? Blue;

        /// <summary>
        /// Optional per-frame alpha (opacity) in the 0 - 1 range. Applied to the Sprite when non-null.
        /// Independent of ColorOperation.
        /// </summary>
        public float? Alpha;

        /// <summary>
        /// Optional per-frame color operation. Applied to the Sprite when non-null, gating how the
        /// Red/Green/Blue channels combine with the texture.
        /// </summary>
        public FlatRedBall.Graphics.ColorOperation? ColorOperation;

        #region Keyframe interpolation (optional, per-frame - see KeyframeEvaluator)

        /// <summary>
        /// When true this frame is not an offset keyframe: its own RelativeX/RelativeY and its offset curve are
        /// ignored, and the previous offset keyframe's curve spans across it.
        /// </summary>
        public bool SkipOffsetKeyframe;

        /// <summary>
        /// When true this frame is not a color keyframe: its own Red/Green/Blue/Alpha and its color curve are
        /// ignored, and the previous color keyframe's curve spans across it. ColorOperation still applies.
        /// </summary>
        public bool SkipColorKeyframe;

        /// <summary>
        /// When true this frame is not a scale keyframe: its own ScaleX/ScaleY and its scale curve are ignored, and
        /// the previous scale keyframe's curve spans across it.
        /// </summary>
        public bool SkipScaleKeyframe;

        private string mScaleInterpolation;
        private string mScaleEasing;
        private KeyframeCurve mScaleCurve;

        private string mOffsetInterpolation;
        private string mOffsetEasing;
        private string mColorInterpolation;
        private string mColorEasing;
        private KeyframeCurve mOffsetCurve;
        private KeyframeCurve mColorCurve;

        /// <summary>
        /// The curve type name (Back, Bounce, Circular, Cubic, Elastic, Exponential, Instant, Linear, Quadratic,
        /// Quartic, Quintic, Sinusoidal) from this frame's offset to the next offset keyframe's, exactly as stored
        /// in the file. Null, empty, "Instant" or an unrecognized name means snap (hold until the next keyframe).
        /// </summary>
        public string OffsetInterpolation
        {
            get { return mOffsetInterpolation; }
            set
            {
                mOffsetInterpolation = value;
                mOffsetCurve = KeyframeCurve.Parse(mOffsetInterpolation, mOffsetEasing);
            }
        }

        /// <summary>The easing (In, Out or InOut) of the offset curve, exactly as stored in the file. Null or unrecognized means Out.</summary>
        public string OffsetEasing
        {
            get { return mOffsetEasing; }
            set
            {
                mOffsetEasing = value;
                mOffsetCurve = KeyframeCurve.Parse(mOffsetInterpolation, mOffsetEasing);
            }
        }

        /// <summary>The curve type name from this frame's color to the next color keyframe's. See <see cref="OffsetInterpolation"/>.</summary>
        public string ColorInterpolation
        {
            get { return mColorInterpolation; }
            set
            {
                mColorInterpolation = value;
                mColorCurve = KeyframeCurve.Parse(mColorInterpolation, mColorEasing);
            }
        }

        /// <summary>The easing (In, Out or InOut) of the color curve, exactly as stored in the file. Null or unrecognized means Out.</summary>
        public string ColorEasing
        {
            get { return mColorEasing; }
            set
            {
                mColorEasing = value;
                mColorCurve = KeyframeCurve.Parse(mColorInterpolation, mColorEasing);
            }
        }

        /// <summary>The curve type name from this frame's scale to the next scale keyframe's. See <see cref="OffsetInterpolation"/>.</summary>
        public string ScaleInterpolation
        {
            get { return mScaleInterpolation; }
            set
            {
                mScaleInterpolation = value;
                mScaleCurve = KeyframeCurve.Parse(mScaleInterpolation, mScaleEasing);
            }
        }

        /// <summary>The easing (In, Out or InOut) of the scale curve, exactly as stored in the file. Null or unrecognized means Out.</summary>
        public string ScaleEasing
        {
            get { return mScaleEasing; }
            set
            {
                mScaleEasing = value;
                mScaleCurve = KeyframeCurve.Parse(mScaleInterpolation, mScaleEasing);
            }
        }

        /// <summary>The parsed scale curve. Snap unless <see cref="ScaleInterpolation"/> names a known curve.</summary>
        [XmlIgnore]
        public KeyframeCurve ScaleCurve => mScaleCurve;

        /// <summary>The parsed offset curve. Snap unless <see cref="OffsetInterpolation"/> names a known curve.</summary>
        [XmlIgnore]
        public KeyframeCurve OffsetCurve => mOffsetCurve;

        /// <summary>The parsed color curve. Snap unless <see cref="ColorInterpolation"/> names a known curve.</summary>
        [XmlIgnore]
        public KeyframeCurve ColorCurve => mColorCurve;

        /// <summary>
        /// Whether this frame uses any keyframe feature: a skip flag or a curve that is not snap. Chains
        /// where no frame does are played exactly as before keyframe interpolation existed.
        /// </summary>
        [XmlIgnore]
        public bool HasKeyframeData =>
            SkipOffsetKeyframe || SkipColorKeyframe || SkipScaleKeyframe ||
            !mOffsetCurve.IsSnap || !mColorCurve.IsSnap || !mScaleCurve.IsSnap;

        #endregion

        #endregion

        #region Properties

        public List<Instruction> Instructions
        {
            get;
            private set;
        }

        /// <summary>
        /// Named events raised when a SequenceInstance's playback enters this frame. A Sprite ignores them.
        /// </summary>
        public List<AnimationFrameEvent> Events
        {
            get;
            private set;
        } = new List<AnimationFrameEvent>();

        public Vector3 RelativePosition => new Vector3(RelativeX, RelativeY, 0);

        #endregion

        #region Methods

        #region Constructors

        #region XML Docs
        /// <summary>
        /// Creates a new AnimationFrame.
        /// </summary>
        #endregion
        public AnimationFrame() 
        {
            Instructions = new List<Instruction>();
        }

        #region XML Docs
        /// <summary>
        /// Creates a new AnimationFrame.
        /// </summary>
        /// <param name="texture">The Texture2D to use for this AnimationFrame.</param>
        /// <param name="frameLength">The amount of time in seconds that this AnimationFrame will display for when 
        /// it is used in an AnimationChain.</param>
        #endregion
        public AnimationFrame(Texture2D texture, float frameLength)
        {
            Texture = texture;
            FrameLength = frameLength;
            FlipHorizontal = false;
            FlipVertical = false;
            FlipDiagonal = false;
            
            Instructions = new List<Instruction>();

            if (texture != null)
            {
                TextureName = texture.Name;
            }
        }

        #region XML Docs
        /// <summary>
        /// Creates a new AnimationFrame.
        /// </summary>
        /// <param name="textureName">The string name of the Texture2D to use for this AnimationFrame.
        /// This will be loaded through the content pipeline using the arugment contentManagerName.</param>
        /// <param name="frameLength">The amount of time in seconds that this AnimationFrame will display for when
        /// it is used in an AnimationChain.</param>
        /// <param name="contentManagerName">The content manager name to use when loading the Texture2D .</param>
        #endregion
        public AnimationFrame(string textureName, float frameLength, string contentManagerName)
        {
            Texture = FlatRedBallServices.Load<Texture2D>(textureName, contentManagerName);
            FrameLength = frameLength;
            FlipHorizontal = false;
            FlipVertical = false;
            FlipDiagonal = false;

            Instructions = new List<Instruction>();

            TextureName = textureName;
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Creates a new AnimationFrame with identical properties.  The new AnimationFrame
        /// will not belong to the AnimationChain that this AnimationFrameBelongs to unless manually
        /// added.
        /// </summary>
        /// <returns>The new AnimationFrame instance.</returns>
        public AnimationFrame Clone()
        {
            var newAnimationFrame = this.MemberwiseClone() as AnimationFrame;

            newAnimationFrame.Events = new List<AnimationFrameEvent>(Events.Count);
            foreach (AnimationFrameEvent frameEvent in Events)
            {
                newAnimationFrame.Events.Add(frameEvent.Clone());
            }

            if(ShapeCollectionSave != null)
            {
                newAnimationFrame.ShapeCollectionSave = this.ShapeCollectionSave.Clone();
            }

            return newAnimationFrame;
        }

        #region XML Docs
        /// <summary>
        /// Returns a string representation of this.
        /// </summary>
        /// <returns>String representation of this.</returns>
        #endregion
        public override string ToString()
        {
            if (Texture != null)
                return Texture.Name.ToString();
            else
                return "<EMPTY>";
        }

        #endregion

        #endregion

        #region IEquatable<AnimationFrame> Members

        bool IEquatable<AnimationFrame>.Equals(AnimationFrame other)
        {
            return this == other;
        }

        #endregion
    }
}
