using System;
using System.Collections.Generic;
using System.Text;

using FlatRedBall.Graphics;
using FlatRedBall.Graphics.Animation;
using FlatRedBall.Gui;
using FlatRedBall.Input;

using FlatRedBall.Math;
using FlatRedBall.Math.Geometry;


using Microsoft.Xna.Framework.Graphics;
using AnimationChain = FlatRedBall.Graphics.Animation.AnimationChain;
using Vector3 = Microsoft.Xna.Framework.Vector3;
using Vector2 = Microsoft.Xna.Framework.Vector2;
//using FlatRedBall.Content.Scene;
using FileManager = FlatRedBall.IO.FileManager;
using AnimationChainList = FlatRedBall.Graphics.Animation.AnimationChainList;
using IInstructable = FlatRedBall.Instructions.IInstructable;
using Matrix = Microsoft.Xna.Framework.Matrix;
using FlatRedBall.ManagedSpriteGroups;
using FlatRedBall.Utilities;
using FlatRedBall.Graphics.Texture;
using System.Threading.Tasks;
using System.Threading;

namespace FlatRedBall
{
    /// <summary>
    /// Delegate for methods which can be assigned to the Sprite for every-frame
    /// custom logic or when a Sprite is removed.
    /// </summary>
    /// <remarks>
    /// <seealso cref="FlatRedBall.Sprite.Remove"/>
    /// </remarks>
    /// <param name="sprite">The Sprite on which the logic should execute.</param>
    [Obsolete("Do not use this, Sprite custom behaviors have been deprecated in favor of entity CustomActivity")]
    public delegate void SpriteCustomBehavior(Sprite sprite);

    /// <summary>
    /// A visual element which can display an entire Texture2D, part of a Texture2D, or solid color.
    /// </summary>
    /// <remarks>
    /// Sprites are one of the most common objects used in FlatRedBall. They are typically used to visualize entities (player, enemies, bullets, power-ups).
    /// Sprites can also be used for particles and other standalone visuals which are not tied to entities. Sprites support a variety of features including
    /// velocity, acceleration, drag, rotation, attachment, AnimationChain animations, color operations, and scaling.
    /// </remarks>
    public partial class Sprite : PositionedObject, IAnimationChainAnimatable, IScalable, IVisible, IAnimatable, IColorable, ICursorSelectable,
        ITexturable
#if !MONOGAME
        , IMouseOver
#endif
    {
        #region Fields

        /// <summary>
        /// Whether the Sprite should be rotated to always face the camera. If true, the Sprite will always face the camera. This is typically only used in 3D games with a camera that can rotate.
        /// </summary>
        public bool IsBillboarded;

        #region Color/Fade
        float mAlphaRate;
        float mRedRate;
        float mGreenRate;
        float mBlueRate;

        protected internal ColorOperation mColorOperation;
        protected internal BlendOperation mBlendOperation;

        // Individual color values used to only be on MonoDroid and WP7, but we need
        // them on PC for premult alpha when using ColorOperation.Color.
        // They are "protected internal" to skip property access and speed things up a little.
        protected internal float mRed;
        protected internal float mGreen;
        protected internal float mBlue;
        protected internal float mAlpha;
        #endregion

        #region ICursorSelectable
        protected bool mCursorSelectable;
        #endregion

        #region Texture and pixel size
        // Made mTexture protected internal to avoid a getter in tight loops
        // and also to allow users to swap the texture without altering the
        // sprite's internal states in derived classes.
        protected internal Texture2D mTexture;
        internal float mPixelSize;
        // The current animation frame's (glided) ScaleX/ScaleY, multiplied onto the texture-derived size.
        float mAnimationFrameScaleX = 1;
        float mAnimationFrameScaleY = 1;
        bool mFlipHorizontal;
        bool mFlipVertical;
        bool mFlipDiagonal;
        #endregion

        #region Scale

        float mScaleX;
        float mScaleY;
        float mScaleXVelocity;
        float mScaleYVelocity;

        #endregion

        #region Animation

        // September 21, 2011 (Victor Chelaru)
        // This used to default to false but I think
        // it's best for it to default to true.  The reason
        // is that if it defaults to false, someone might assign
        // an AnimationChain and not know why...and wonder what is
        // going on.  But if we default it to true then it'll make sense
        // why the Sprite is animating when its AnimationChain is assigned.
        bool mAnimate = true;

        // December 1, 2011 (Victor Chelaru)
        // This used to be false but now the typical
        // setup is to have a Sprite attached to an Entity.
        // Users expect that relative values will apply.
        bool mUseAnimationRelativePosition = true;
        AnimationChainList mAnimationChains;
        int mCurrentChainIndex;

        float mAnimationSpeed;

        internal bool mJustCycled;
        internal bool mJustChangedFrame;

        int mCurrentFrameIndex;
        double mTimeIntoAnimation;

        bool mIgnoreAnimationChainTextureFlip;

        /// <summary>
        /// Whether the Sprite code will tolerate (not throw exceptions)
        /// CurrentChainName assignments which do not exist in the code. Normally
        /// this is false. This is set to true in edit mode.
        /// </summary>
        public static bool TolerateMissingAnimations = false;

        #endregion

        #region Particle Fields

        /// <summary>
        /// Used by particles to flag a particular Sprite as empty.
        /// </summary>
        /// <remarks>
        /// The SpriteManager is responsible for particle recycling and uses this value to indicate
        /// whether a Sprite is currently used.  This should not be manually modified.
        /// </remarks>
        internal bool mEmpty;
        internal int mParticleIndex;
        double mTimeCreated;
        #endregion

        #region Internal Drawing members
        internal bool mInCameraView;
        internal bool mAutomaticallyUpdated;
        protected internal VertexPositionColorTexture[] mVerticesForDrawing; // Made protected internal to allow skipping the property in derived classes
        internal Vector3 mOldPosition; // used when sorting along forward vector to hold old position
        protected internal SpriteVertex[] mVertices;

        internal bool mOrdered = true;
        #endregion

        // Made protected to allow skipping the property in derived classes
        protected bool mVisible;

        #endregion

        #region Properties


        #region IColorable

        /// <summary>
        /// Controls the Sprite's transparency. A value of 1 is fully opaque, a value of 0 is fully transprent.
        /// </summary>
        /// <remarks>
        /// Alpha controls a Sprite's transparency.   A completely opaque Sprite has an
        /// Alpha of 1 while a completely transparent object has an Alpha of 0.
        ///
        /// Setting the AlphaRate of a completely opaque Sprite to -1 will
        /// make the sprite disappear in one second.  Invisible Sprites continue
        /// to remain in memory and are managed by the SpriteManager.  The Alpha variable
        /// will automatically regulate itself if the value is set to something outside of the
        /// 0 - 1 range.
        /// </remarks>
        public float Alpha
        {
            get { return mVertices[0].Color.W; }
            set
            {
                value =
                    System.Math.Min(FlatRedBall.Graphics.GraphicalEnumerations.MaxColorComponentValue, value);
                value =
                    System.Math.Max(0, value);

                mVertices[0].Color.W = value;
                mVertices[1].Color.W = value;
                mVertices[2].Color.W = value;
                mVertices[3].Color.W = value;

                mAlpha = value;
                UpdateVertexColorsAccordingToAlpha();
            }
        }

        /// <summary>
        /// Sets the rate at which the Alpha property changes.  This is in units per second.  A fully opaque
        /// Sprite (Alpha = 1) will disappear in 1 second if its AlphaRate is set to -1.
        /// </summary>
        /// <remarks>
        /// The AlphaRate changes Alpha as follows:
        /// <para>
        /// Alpha += AlphaRate * TimeManager.SecondDifference;
        /// </para>
        /// This is automatically applied if the Sprite is managed by the SpriteManager (usually the case).
        /// </remarks>
        public float AlphaRate
        {
            get { return mAlphaRate; }
            set
            {
                mAlphaRate = value;
            }
        }

        /// <summary>
        /// Updates all vertex colors according to the current Alpha value considering the current ColorOperation.
        /// </summary>
        public void UpdateVertexColorsAccordingToAlpha()
        {

            float redValue = mRed;
            float greenValue = mGreen;
            float blueValue = mBlue;


            if (ColorOperation == Graphics.ColorOperation.Color)
            {
                redValue = mRed * mAlpha;
                greenValue = mGreen * mAlpha;
                blueValue = mBlue * mAlpha;
            }

            else
            {
                redValue = mRed;
                greenValue = mGreen;
                blueValue = mBlue;
            }


            if ((Texture == null || ColorOperation == Graphics.ColorOperation.Color) &&
                (mBlendOperation == Graphics.BlendOperation.Modulate || mBlendOperation == Graphics.BlendOperation.Modulate2X)
                )
            {
                float toWhiteInterpolationValue = 1 - mAlpha;


                redValue = redValue + (1 - redValue) * toWhiteInterpolationValue;
                greenValue = greenValue + (1 - greenValue) * toWhiteInterpolationValue;
                blueValue = blueValue + (1 - blueValue) * toWhiteInterpolationValue;

            }

            mVertices[0].Color.X = redValue;
            mVertices[1].Color.X = redValue;
            mVertices[2].Color.X = redValue;
            mVertices[3].Color.X = redValue;

            mVertices[0].Color.Y = greenValue;
            mVertices[1].Color.Y = greenValue;
            mVertices[2].Color.Y = greenValue;
            mVertices[3].Color.Y = greenValue;

            mVertices[0].Color.Z = blueValue;
            mVertices[1].Color.Z = blueValue;
            mVertices[2].Color.Z = blueValue;
            mVertices[3].Color.Z = blueValue;



        }

        /// <summary>
        /// The red component of the color value to be used with the color operation.
        /// This value should be between 0 and 1.
        /// </summary>
        public float Red
        {
            get
            {
                return mRed;

            }
            set
            {
                value =
                    System.Math.Min(FlatRedBall.Graphics.GraphicalEnumerations.MaxColorComponentValue, value);
                value =
                    System.Math.Max(-FlatRedBall.Graphics.GraphicalEnumerations.MaxColorComponentValue, value);

                mRed = value;

                UpdateVertexColorsAccordingToAlpha();

            }
        }

        /// <summary>
        /// The green component of the color value to be used with the color operation. This value should be between 0 and 1.
        /// </summary>
        public float Green
        {
            get
            {
                return mGreen;
            }
            set
            {
                value =
                    System.Math.Min(FlatRedBall.Graphics.GraphicalEnumerations.MaxColorComponentValue, value);
                value =
                    System.Math.Max(-FlatRedBall.Graphics.GraphicalEnumerations.MaxColorComponentValue, value);

                mGreen = value;

                UpdateVertexColorsAccordingToAlpha();
            }
        }

        /// <summary>
        /// The blue component of the color value to be used with the color operation. This value should be between 0 and 1.
        /// </summary>
        public float Blue
        {
            get
            {
                return mBlue;
            }
            set
            {
                value =
                    System.Math.Min(FlatRedBall.Graphics.GraphicalEnumerations.MaxColorComponentValue, value);
                value =
                    System.Math.Max(-FlatRedBall.Graphics.GraphicalEnumerations.MaxColorComponentValue, value);

                mBlue = value;

                UpdateVertexColorsAccordingToAlpha();
            }
        }

        public float RedRate
        {
            get { return mRedRate; }
            set
            {
                mRedRate = value;
            }
        }

        public float GreenRate
        {
            get { return mGreenRate; }
            set
            {
                mGreenRate = value;
            }
        }

        public float BlueRate
        {
            get { return mBlueRate; }
            set
            {
                mBlueRate = value;
            }
        }

        public Microsoft.Xna.Framework.Color Color
        {
            get
            {
                return new Microsoft.Xna.Framework.Color(
                    (byte)(mRed * 255),
                    (byte)(mGreen * 255),
                    (byte)(mBlue * 255),
                    (byte)(mAlpha * 255));
            }
            set
            {
                Red = value.R / 255f;
                Green = value.G / 255f;
                Blue = value.B / 255f;
                Alpha = value.A / 255f;
            }
        }

        public ColorOperation ColorOperation
        {
            get { return mColorOperation; }
            set
            {
#if DEBUG
                // Check for unsupported color operations
                if(Debugging.CrossPlatform.ShouldApplyRestrictionsFor(Debugging.Platform.iOS) ||
                    Debugging.CrossPlatform.ShouldApplyRestrictionsFor(Debugging.Platform.Android) ||
                    Debugging.CrossPlatform.ShouldApplyRestrictionsFor(Debugging.Platform.WindowsRt))
                {
                    if(value == Graphics.ColorOperation.Add || value == Graphics.ColorOperation.AddSubtract || value == Graphics.ColorOperation.Subtract ||
                        value == Graphics.ColorOperation.InterpolateColor || value == Graphics.ColorOperation.InverseTexture ||
                        value == Graphics.ColorOperation.Modulate2X || value == Graphics.ColorOperation.Modulate4X)
                    {
                        throw new Exception("The color operation " + value + " is not available due to platform restrictions");
                    }
                }

#endif



                mColorOperation = value;

                UpdateVertexColorsAccordingToAlpha();
            }
        }

        public BlendOperation BlendOperation
        {
            get { return mBlendOperation; }
            set
            {
                mBlendOperation = value;

                UpdateVertexColorsAccordingToAlpha();
            }
        }


        #endregion

        #region Texture and PixelSize
        /// <summary>
        /// The texture to be displayed by the Sprite.
        /// </summary>
        [ExportOrder(0)]
        public Texture2D Texture
        {
            get { return mTexture; }
            set
            {
				if (mTexture != value)
				{
					mTexture = value;

					if (this.TextureAddressMode != Microsoft.Xna.Framework.Graphics.TextureAddressMode.Clamp &&
					               FlatRedBallServices.GraphicsDevice.GraphicsProfile == GraphicsProfile.Reach && mTexture != null)
					{
						bool isNotPowerOfTwo = !MathFunctions.IsPowerOfTwo (mTexture.Width) ||
						                                     !MathFunctions.IsPowerOfTwo (mTexture.Height);

						if (isNotPowerOfTwo)
						{
							throw new NotImplementedException (
								"The texture " +
								mTexture.Name +
								" must be power of two if using non-Clamp texture address mode on Reach");
						}
					}

					UpdateVertexColorsAccordingToAlpha ();

					UpdateScale ();
				}
            }
        }

        AtlasedTexture atlasedTexture;
        public AtlasedTexture AtlasedTexture
        {
            get
            {
                return atlasedTexture;
            }
            set
            {
                atlasedTexture = value;

                // todo - eventually we don't want to modify the original values, just use this in rendering, but
                // I'm doing this to get it implemented quickly:
                Texture = atlasedTexture.Texture;
                LeftTexturePixel = atlasedTexture.SourceRectangle.Left;
                TopTexturePixel = atlasedTexture.SourceRectangle.Top;
                RightTexturePixel = atlasedTexture.SourceRectangle.Right;
                BottomTexturePixel = atlasedTexture.SourceRectangle.Bottom;
            }
        }

        [ExportOrder(1)]
        [Obsolete("Use TextureScale")]
        public float PixelSize
        {
            get { return mPixelSize; }
            set
            {
                mPixelSize = value;

                UpdateScale();

            }
        }

        /// <summary>
        /// The relationship between the displayed portion of the Sprite's texture and
        /// its Width/Height. If this value is less than or equal to 0, then Width and Height
        /// values are not set according to the displayed portion of the Sprite's texture. Otherwise,
        /// the displayed portion of the texture are multiplied by this value to determine the Sprite's
        /// Width and Height.
        /// </summary>
        public float TextureScale
        {
            get
            {
                return mPixelSize * 2.0f;
            }
            set
            {
                PixelSize = value / 2.0f;
            }
        }


        /// <summary>
        /// Whether to flip the Sprite's texture on the y Axis (left and right switch).
        /// </summary>
        /// <remarks>
        /// This kind of texture rotation can be accomplished by simply rotating
        /// a Sprite on its yAxis; however, there are times when this
        /// is inconvenient or impossible due to attachment relationships.  There
        /// is no efficiency consequence for using either method.  If a Sprite
        /// is animated, this value will be overwritten by the AnimationChain being used.
        /// </remarks>
        public bool FlipHorizontal
        {
            get { return mFlipHorizontal; }
            set { mFlipHorizontal = value; }
        }

        /// <summary>
        /// Whether to flip the Sprite's texture on the x Axis (top and bottom switch).
        /// </summary>
        /// <remarks>
        /// This kind of texture rotation can be accomplished by simply rotating a
        /// Sprite on its xAxis; however, there are times when this
        /// is inconvenient or impossible due to attachment relationships.
        /// There is no efficiency consequence for using either method.  If a Sprite
        /// is animated, this value will be overwritten by the AnimationChain being used.
        /// </remarks>
        public bool FlipVertical
        {
            get { return mFlipVertical; }
            set { mFlipVertical = value; }
        }

        /// <summary>
        /// Whether to flip the Sprite's texture diagonally (mirrored about the line running from
        /// the top-left to the bottom-right). Combines with FlipHorizontal/FlipVertical to produce
        /// all 8 orientations of a square. If a Sprite is animated, this value will be overwritten
        /// by the AnimationChain being used.
        /// </summary>
        public bool FlipDiagonal
        {
            get { return mFlipDiagonal; }
            set
            {
                if (mFlipDiagonal != value)
                {
                    mFlipDiagonal = value;
                    UpdateScale();
                }
            }
        }

        /// <summary>
        /// The top coordinate in texture coordinates on the sprite. Default is 0.
        /// This value is in texture coordinates, not pixels. A value of 1 represents the bottom side of the texture.
        /// </summary>
        [ExportOrder(2)]
        public float TopTextureCoordinate
        {
            get { return mVertices[0].TextureCoordinate.Y; }
            set
            {
                mVertices[0].TextureCoordinate.Y = value;
                mVertices[1].TextureCoordinate.Y = value;

                UpdateScale();
            }
        }

        /// <summary>
        /// The top pixel displayed on the sprite. Default is 0.
        /// This value is in pixel coordinates, so it typically ranges from 0 to the height of the referenced texture.
        /// </summary>
        [ExportOrder(2)]
        public float TopTexturePixel
        {
            get
            {
                if (Texture != null)
                {
                    return TopTextureCoordinate * Texture.Height;
                }
                else
                {
                    return 0;
                }
            }
            set
            {
                if (Texture != null)
                {
                    TopTextureCoordinate = value / Texture.Height;
                }
                else
                {
                    throw new Exception("You must have a Texture set before setting this value");
                }
            }
        }

        /// <summary>
        /// The bottom coordinate in texture coordinates on the sprite. Default is 1.
        /// This value is in texture coordinates, not pixels. A value of 1 represents the bottom side of the texture.
        /// </summary>
        [ExportOrder(2)]
        public float BottomTextureCoordinate
        {
            get { return mVertices[2].TextureCoordinate.Y; }
            set
            {
                mVertices[2].TextureCoordinate.Y = value;
                mVertices[3].TextureCoordinate.Y = value;

                UpdateScale();
            }
        }


        /// <summary>
        /// The bottom pixel displayed on the sprite. Default is the height of the texture.
        /// This value is in pixel coordiantes, so it typically ranges from 0 to the height of the referenced texture.
        /// </summary>
        [ExportOrder(2)]
        public float BottomTexturePixel
        {
            get
            {
                if (Texture != null)
                {
                    return BottomTextureCoordinate * Texture.Height;
                }
                else
                {
                    return 0;
                }
            }
            set
            {
                if (Texture != null)
                {
                    BottomTextureCoordinate = value / Texture.Height;
                }
                else
                {
                    throw new Exception("You must have a Texture set before setting this value");
                }
            }
        }

        /// <summary>
        /// The left coordinate in texture coordinates on the sprite. Default is 0.
        /// This value is in texture coordinates, not pixels. A value of 1 represents the right side of the texture.
        /// </summary>
        [ExportOrder(2)]
        public float LeftTextureCoordinate
        {
            get { return mVertices[0].TextureCoordinate.X; }
            set
            {
                mVertices[0].TextureCoordinate.X = value;
                mVertices[3].TextureCoordinate.X = value;

                UpdateScale();
            }
        }

        /// <summary>
        /// The left pixel displayed on the sprite. Default is 0.
        /// This value is in pixel coordinates, so it typically ranges from 0 to the width of the referenced texture.
        /// </summary>
        [ExportOrder(2)]
        public float LeftTexturePixel
        {
            get
            {
                if (Texture != null)
                {
                    return LeftTextureCoordinate * Texture.Width;
                }
                else
                {
                    return 0;
                }
            }
            set
            {
                if (Texture != null)
                {
                    LeftTextureCoordinate = value / Texture.Width;
                }
                else
                {
                    throw new Exception("You must have a Texture set before setting this value");
                }
            }
        }

        /// <summary>
        /// The right coordinate in texture coordinates on the sprite. Default is 1.
        /// This value is in texture coordinates, not pixels. A value of 1 represents the right side of the texture.
        /// </summary>
        [ExportOrder(2)]
        public float RightTextureCoordinate
        {
            get { return mVertices[1].TextureCoordinate.X; }
            set
            {
                mVertices[1].TextureCoordinate.X = value;
                mVertices[2].TextureCoordinate.X = value;

                UpdateScale();
            }
        }

        /// <summary>
        /// The right pixel displayed on the sprite. Default is the width of the texture.
        /// This value is in pixel coordinates, so it typically ranges from 0 to the width of the referenced texture.
        /// </summary>
        [ExportOrder(2)]
        public float RightTexturePixel
        {
            get
            {
                if (Texture != null)
                {
                    return RightTextureCoordinate * Texture.Width;
                }
                else
                {
                    return 0;
                }
            }
            set
            {
                if (mTexture != null)
                {
                    RightTextureCoordinate = value / (float)mTexture.Width;
                }
                else
                {
                    throw new Exception("You must have a Texture set before setting this value");
                }
            }
        }

        /// <summary>
        /// Controls how the Sprite's treats texture coordinates outside of the 0-1 normalized coordinates.
        /// </summary>
        public TextureAddressMode TextureAddressMode;

        /// <summary>
        /// Sets the forced texture filter for this sprite.
        /// By default this is null, and will use the GraphicsOptions TextureFilter.
        /// </summary>
        public TextureFilter? TextureFilter;

        #endregion


        /// <summary>
        /// These can be used to change Sprite appearance
        /// on individual vertices.
        /// </summary>
        /// <remarks>
        /// The index begins counting at the bottom left (index 0)
        /// and increases moving counterclockwise.
        /// 3----2
        /// |    |
        /// |    |
        /// 0----1
        /// </remarks>
        public SpriteVertex[] Vertices => mVertices;

        /// <summary>
        /// Represents the four (4) vertices used to render the Sprite.  This value is set
        /// if the Sprite is either a manuall updated Sprite, or if the SpriteManager's ManualUpdate
        /// method is called on this.
        /// </summary>
        public VertexPositionColorTexture[] VerticesForDrawing
        {
            get { return mVerticesForDrawing; }
        }

        #region Animation

        public bool Animate
        {
            get => mAnimate;
            set => mAnimate = value;
        }

        [ExportOrder(4)]
        public AnimationChainList AnimationChains
        {
            get { return mAnimationChains; }
            set
            {
#if DEBUG
                if (value == null)
                {
                    throw new InvalidOperationException("AnimationChains cannot be set to null. To clear the animations, assign the value to a new AnimationChainList.");
                }

                if(mAnimationChains != value)
                {
                    // only do this if it's changed:
                    foreach(var chain in mAnimationChains)
                    {
                        for (int i = 0; i < chain.Count; i++)
                        {
                            AnimationFrame frame = chain[i];
                            if (frame.Texture?.IsDisposed == true)
                            {
                                var message =
                                    $"The sprite {this.Name} with parent {Parent?.Name} is being assigned an animation chain " +
                                    $"{value.Name} which has a disposed texture in animation {chain.Name} index {i}";
                                throw new InvalidOperationException(message);
                            }
                        }
                    }
                }

#endif
                mAnimationChains = value;
                // If the user sets a new set of chains, then the CurrentChain may not have enough frames, so reset it
                if (mCurrentFrameIndex >= CurrentChain?.Count)
                {
                    mCurrentFrameIndex = 0;
                }
                UpdateTimeBasedOffOfAnimationFrame();
                UpdateToCurrentAnimationFrame();
            }
        }

        /// <summary>
        /// Gets or sets the speed multiplier when playing animations. A value of 1 makes animations play at normal speed.
        /// A value of 2 will play animations twice as fast.
        /// </summary>
        public float AnimationSpeed
        {
            get => mAnimationSpeed;
            set => mAnimationSpeed = value;
        }

        /// <summary>
        /// Gets the current animationChain - retrieved through the CurrentChainIndex property. Setting this sets the CurrentChainName since rather than
        /// a direct reference. Therefore, this chain must be contained in the AnimationChains list.
        /// </summary>
        public AnimationChain CurrentChain
        {
            set
            {
#if DEBUG
                if (AnimationChains.Contains(value) == false)
                {
                    string message = $"The AnimationChains list {AnimationChains.Name} does not contain the assigned AnimationChain {value?.Name}, so it cannot be set";
                    throw new InvalidOperationException(message);
                }
#endif
                CurrentChainName = value?.Name;
            }
            get
            {
                if (mCurrentChainIndex != -1 && mAnimationChains != null && mAnimationChains.Count > 0 && mCurrentChainIndex < mAnimationChains.Count)
                {
                    return mAnimationChains[mCurrentChainIndex];
                }
                else
                    return null;
            }
        }

        /// <summary>
        /// Gets and sets the index of the current AnimationChain in the Sprite's AnimationChains list.
        /// </summary>
        public int CurrentChainIndex
        {
            get => mCurrentChainIndex;
            set
            {
                bool wasChangd = mCurrentChainIndex != value;

                mCurrentChainIndex = value;

                if (wasChangd)
                {
                    // June 20, 2017
                    // Not sure why we
                    // reset the mTimeIntoAnimation
                    // here. Instead, we should be setting
                    // it to preserve the frame. That is, we
                    // should either reset both the frame and
                    // mTimeIntoAnimation to 0, or we should preserve
                    // both. I'm going to preserve both because that seems
                    // to be the intended behavior of the engine, historically:
                    //mTimeIntoAnimation = 0;
                    UpdateToCurrentAnimationFrame();
                    UpdateTimeBasedOffOfAnimationFrame();
                }
            }
        }

        /// <summary>
        /// Gets or sets the name of the current animation chain on the sprite. Setting this value is the recommended way to switch between animations.
        /// Setting this value will search the Sprite's AnimationChains for an animation with a matching name. If the argument differs from the current
        /// animation, the animation is set and played from the beginning. If the current animation matches the assigned value, no changes are made.
        /// </summary>
        public string CurrentChainName
        {
            get
            {
                if (mAnimationChains != null && mAnimationChains.Count != 0 && mCurrentChainIndex != -1 && mAnimationChains != null)
                {
                    return mAnimationChains[mCurrentChainIndex].Name;
                }
                else
                {
                    return null;
                }
            }
            set
            {
#if DEBUG
                if (mAnimationChains == null && !string.IsNullOrEmpty(value))
                {
                    throw new NullReferenceException("AnimationChains is null - this must be assigned first before setting the CurrentChainName. The reason is because " +
                        "the Sprite doesn't store the CurrentChainName, only the CurrentChainIndex. Setting the CurrentChainName is a shortcut.");
                }
#endif
                ///////////////////Early Out/////////////////////
                if(string.IsNullOrEmpty(value))
                {
                    mCurrentChainIndex = -1;
                    return;
                }
                /////////////////End Early Out//////////////////

                if (mCurrentChainIndex == -1 ||
                    mCurrentChainIndex >= mAnimationChains.Count ||
                    mAnimationChains[mCurrentChainIndex].Name != value)
                {
                    bool wasAnimationSet = false;

                    // If the animation is null, let's not do anything.
                    // This could get set to null through Glue.
                    if (string.IsNullOrEmpty(value))
                    {
                        wasAnimationSet = true;
                        mTimeIntoAnimation = 0;
                        mCurrentChainIndex = -1;

                        ClearTimeRelatedStates();
                    }
                    else
                    {
#if DEBUG
                        if (mAnimationChains == null)
                        {
                            throw new NullReferenceException("AnimationChains haven't been set yet.  Do this first before setting CurrentChainName");
                        }
#endif


                        for (int i = mAnimationChains.Count - 1; i > -1; i--)
                        {
                            if (mAnimationChains[i].Name == value)
                            {
                                mTimeIntoAnimation = 0;
                                mCurrentFrameIndex = 0;
                                wasAnimationSet = true;
                                mCurrentChainIndex = i;

                                ClearTimeRelatedStates();
                                UpdateToCurrentAnimationFrame();

                                break;
                            }
                        }
                    }

                    if (!wasAnimationSet && !TolerateMissingAnimations)
                    {
                        string error = "There is no animation named " + value;

                        if (mAnimationChains?.Name != null)
                        {
                            error += $" in AnimationChain {mAnimationChains?.Name}";
                        }

                        if (mAnimationChains.Count == 0)
                        {
                            if(string.IsNullOrEmpty(this.Name))
                            {
                                error += "\nThis sprite has no animations";
                            }
                            else
                            {
                                error += $"\nThe sprite named {this.Name} has no animations";
                            }
                        }
                        else
                        {
                            error += "\nAvailable animations are:";
                            for (int i = 0; i < mAnimationChains.Count; i++)
                            {
                                error += "\n" + mAnimationChains[i].Name;
                            }
                        }
                        throw new InvalidOperationException(error);
                    }
                }
            }

        }

        /// <summary>
        /// The frame currently displayed by the Sprite. Normally this frame will advance automatically as a Sprite plays an animation. Manually
        /// setting this value updates the Sprite's texture coordiantes and offsets.
        /// </summary>
        public int CurrentFrameIndex
        {
            get { return mCurrentFrameIndex; }
            set
            {
                if (mCurrentFrameIndex != value)
                {
                    mCurrentFrameIndex = value;
                    UpdateTimeBasedOffOfAnimationFrame();
                    UpdateToCurrentAnimationFrame();
                }
            }
        }

        /// <summary>
        /// The current AnimationFrame displayed by this Sprite, or null if no AnimationFrame is being displayed
        /// </summary>
        public AnimationFrame CurrentFrame
        {
            get
            {
                var currentChain = CurrentChain;
                if (currentChain != null && mCurrentFrameIndex > -1 && mCurrentFrameIndex < currentChain.Count)
                {
                    return currentChain[mCurrentFrameIndex];
                }
                return null;
            }
        }

        /// <summary>
        /// Whether this Sprite just changed the AnimationFrame it is displaying due to internal animation activity this frame.
        /// </summary>
        public bool JustChangedFrame
        {
            get { return mJustChangedFrame; }
        }

        /// <summary>
        /// Whether this Sprite just cycled its animation (set its CurrentFrameIndex to 0) due to internal animation activity this frame.
        /// </summary>
        public bool JustCycled
        {
            get { return mJustCycled; }
        }

        public bool UseAnimationRelativePosition
        {
            get { return mUseAnimationRelativePosition; }
            set { mUseAnimationRelativePosition = value; }
        }

        [Obsolete("Use UseAnimationTextureFlip instead")]
        public bool IgnoreAnimationChainTextureFlip
        {
            get { return mIgnoreAnimationChainTextureFlip; }
            set { mIgnoreAnimationChainTextureFlip = value; }
        }

        public bool UseAnimationTextureFlip
        {
            get => !mIgnoreAnimationChainTextureFlip;
            set => mIgnoreAnimationChainTextureFlip = !value;
        }

        /// <summary>
        /// The number of seconds that have passed since the beginning of the animation.
        /// This is effectively the same as setting the CurrentFrameIndex, but allows controlling
        /// the position by time rather than by frame.
        /// </summary>
        public double TimeIntoAnimation
        {
            get
            {
                return mTimeIntoAnimation;
            }
            set
            {
                mTimeIntoAnimation = value;

                UpdateFrameBasedOffOfTimeIntoAnimation();

                UpdateToCurrentAnimationFrame();

            }
        }
        //public double TimeUntilNextFrame
        //{
        //    get { return mTimeUntilNextFrame; }
        //    set { mTimeUntilNextFrame = value; }
        //}

        #endregion

        #region IScalable

        /// <summary>
        /// The distance from the center of the Sprite to its edge, which is equal to Width / 2.
        /// </summary>
        public float ScaleX
        {
            get { return mScaleX; }
            set { mScaleX = value; }
        }

        /// <summary>
        /// The distance from the center of the Sprite to its edge, which is equal to Height / 2.
        /// </summary>
        public float ScaleY
        {
            get { return mScaleY; }
            set { mScaleY = value; }
        }

        public float ScaleXVelocity
        {
            get { return mScaleXVelocity; }
            set { mScaleXVelocity = value; }
        }

        public float ScaleYVelocity
        {
            get { return mScaleYVelocity; }
            set { mScaleYVelocity = value; }
        }

        /// <summary>
        /// Returns the left X of the Sprite, assuming no rotation.
        /// </summary>
        /// <remarks>
        /// If the sprite is rotated, this property will not return the correct value.
        /// </remarks>
        public float Left
        {
            get { return Position.X - mScaleX; }
            set { Position.X = value + mScaleX; }
        }

        /// <summary>
        /// Returns the right X of the sprite, assuming no rotation.
        /// </summary>
        /// <remarks>
        /// If the sprite is rotated, this property will not return the correct value.
        /// </remarks>
        public float Right
        {
            get { return Position.X + mScaleX; }
            set { Position.X = value - mScaleX; }
        }

        /// <summary>
        /// Returns the top Y of the sprite, assuming no rotation.
        /// </summary>
        /// <remarks>
        /// If the sprite is rotated, this property will not return the correct value.
        /// </remarks>
        public float Top
        {
            get { return Position.Y + mScaleY; }
            set { Position.Y = value - mScaleY; }
        }

        /// <summary>
        /// Returns the bottom Y of the sprite, assuming no rotation.
        /// </summary>
        /// <remarks>
        /// If the sprite is rotated, this property will not return the correct value.
        /// </remarks>
        public float Bottom
        {
            get { return Position.Y - mScaleY; }
            set { Position.Y = value + mScaleY; }
        }

        /// <summary>
        /// Returns the left edge of the Sprite relative its Parent.  This value uses RelativeX and Width/2 to calculate this value.
        /// </summary>
        public float RelativeLeft
        {
            get { return RelativePosition.X - mScaleX; }
            set { RelativePosition.X = value + mScaleX; }
        }

        /// <summary>
        /// Returns the right edge of the Sprite relative its Parent.  This value uses RelativeX and Width/2 to calculate this value.
        /// </summary>
        public float RelativeRight
        {
            get { return RelativePosition.X + mScaleX; }
            set { RelativePosition.X = value - mScaleX; }
        }

        /// <summary>
        /// Returns the top edge of the Sprite relative its Parent.  This value uses RelativeY and Height/2 to calculate this value.
        /// </summary>
        public float RelativeTop
        {
            get { return RelativePosition.Y + mScaleY; }
            set { RelativePosition.Y = value - mScaleY; }
        }

        /// <summary>
        /// Returns the bottom edge of the Sprite relative its Parent.  This value uses RelativeY and Height/2 to calculate this value.
        /// </summary>
        public float RelativeBottom
        {
            get { return RelativePosition.Y - mScaleY; }
            set { RelativePosition.Y = value + mScaleY; }
        }

        /// <summary>
        /// The Sprite's Width in absolute world coordinates. This value may be set according
        /// to the currently displayed texture and texture coordinates if TextureScale is greater than 0.
        /// </summary>
        public float Width
        {
            get
            {
                return ScaleX * 2;
            }
            set
            {
                ScaleX = value / 2.0f;
            }
        }

        /// <summary>
        /// The Sprite's Height in absolute world coordinates. This value may be set according
        /// to the currently displayed texture and texture coordinates if TextureScale is greater than 0.
        /// </summary>
        public float Height
        {
            get
            {
                return ScaleY * 2;
            }
            set
            {
                ScaleY = value / 2.0f;
            }
        }

        #endregion

        #region XML Docs
        /// <summary>
        /// The time returned by the TimeManager when the Sprite was created.
        /// </summary>
        /// <remarks>
        /// This value is automatically set when the Sprite
        /// is added through the SpriteManager.  If a Sprite is created manually (either as a
        /// Sprite or a class inheriting from the Sprite class) this value should be set manually
        /// if it is to be used later.
        /// </remarks>
        #endregion
        public double TimeCreated
        {
            get { return mTimeCreated; }
            set { mTimeCreated = value; }
        }

        /// <summary>
        /// Controls the visibility of the Sprite
        /// </summary>
        /// <remarks>
        /// This variable controls the visiblity of the Sprite.  Sprites are visible
        /// by default.  Setting Visible to false will make the sprite invisible, but
        /// the Sprite will continue to behave regularly; custom behavior, movement, attachment,
        /// and animation are still executed, and collision is possible.
        /// </remarks>
        public virtual bool Visible
        {
            get { return mVisible; }
            set
            {
                mVisible = value;
            }
        }

        #region ICursorSelectable
        [Obsolete("This property exists to support (old) .scnx files. This should not be used in modern FRB projects.")]
        public bool CursorSelectable
        {
            get { return mCursorSelectable; }
            set { mCursorSelectable = value; }
        }
        #endregion

        #endregion

        #region Events

        // Vic says - I tried removing this but it is used by particles so we'd need a new list for particles to be removed when out of screen.
        [Obsolete("Do not use this!  This will go away.  Use FRB entities instead", error:true)]
        public SpriteCustomBehavior CustomBehavior;

        [Obsolete("Do not use this!  This will go away.  Use FRB entities instead")]
        public event SpriteCustomBehavior Remove;
        #endregion

        #region Methods

        #region Constructor


        public Sprite()
            : base()
        {
            mVisible = true;

            mScaleX = 1;
            mScaleY = 1;

            mVertices = new SpriteVertex[4];

            mVertices[0] = new SpriteVertex();
            mVertices[1] = new SpriteVertex();
            mVertices[2] = new SpriteVertex();
            mVertices[3] = new SpriteVertex();

            mVertices[0].TextureCoordinate.X = 0;
            mVertices[0].TextureCoordinate.Y = 0;
            mVertices[0].Scale = new Vector2(-1, 1);

            mVertices[1].TextureCoordinate.X = 1;
            mVertices[1].TextureCoordinate.Y = 0;
            mVertices[1].Scale = new Vector2(1, 1);

            mVertices[2].TextureCoordinate.X = 1;
            mVertices[2].TextureCoordinate.Y = 1;
            mVertices[2].Scale = new Vector2(1, -1);

            mVertices[3].TextureCoordinate.X = 0;
            mVertices[3].TextureCoordinate.Y = 1;
            mVertices[3].Scale = new Vector2(-1, -1);

            TimeCreated = TimeManager.CurrentTime;

            Alpha = GraphicalEnumerations.MaxColorComponentValue;

            ColorOperation = ColorOperation.Texture;
            mAnimationChains = new AnimationChainList();
            mCurrentChainIndex = -1;
            mAnimationSpeed = 1;

            TextureAddressMode = TextureAddressMode.Clamp;

            mCursorSelectable = true;

        }

        #endregion

        #region Internal Methods

        [Obsolete("This is no longer supported")]
        internal void OnCustomBehavior()
        {
            //if (CustomBehavior != null)
            //    CustomBehavior(this);
        }

        internal void OnRemove()
        {
            if (Remove != null)
                Remove(this);
        }

        protected internal void UpdateVertices()
        {
            // Vic says: I tried to optimize this on
            // March 6, 2011 for the windows phone - I
            // couldn't get it to run any faster on the
            // the emulator.  Seems like it's pretty darn
            // optimized.
            mVertices[0].Position.X = (mScaleX * mVertices[0].Scale.X);
            mVertices[1].Position.X = (mScaleX * mVertices[1].Scale.X);
            mVertices[2].Position.X = (mScaleX * mVertices[2].Scale.X);
            mVertices[3].Position.X = (mScaleX * mVertices[3].Scale.X);

            mVertices[0].Position.Y = (mScaleY * mVertices[0].Scale.Y);
            mVertices[1].Position.Y = (mScaleY * mVertices[1].Scale.Y);
            mVertices[2].Position.Y = (mScaleY * mVertices[2].Scale.Y);
            mVertices[3].Position.Y = (mScaleY * mVertices[3].Scale.Y);

            mVertices[0].Position.Z = 0;
            mVertices[1].Position.Z = 0;
            mVertices[2].Position.Z = 0;
            mVertices[3].Position.Z = 0;

            if (IsBillboarded)
            {
                Matrix modifiedMatrix =  mRotationMatrix * Camera.Main.RotationMatrix;

                MathFunctions.TransformVector(ref mVertices[0].Position, ref modifiedMatrix);
                MathFunctions.TransformVector(ref mVertices[1].Position, ref modifiedMatrix);
                MathFunctions.TransformVector(ref mVertices[2].Position, ref modifiedMatrix);
                MathFunctions.TransformVector(ref mVertices[3].Position, ref modifiedMatrix);
            }
            else
            {
                MathFunctions.TransformVector(ref mVertices[0].Position, ref mRotationMatrix);
                MathFunctions.TransformVector(ref mVertices[1].Position, ref mRotationMatrix);
                MathFunctions.TransformVector(ref mVertices[2].Position, ref mRotationMatrix);
                MathFunctions.TransformVector(ref mVertices[3].Position, ref mRotationMatrix);
            }

            mVertices[0].Position += Position;
            mVertices[1].Position += Position;
            mVertices[2].Position += Position;
            mVertices[3].Position += Position;

        }


        #endregion

        #region Initialize

        public override void Initialize()
        {
            Initialize(true);
        }

        public override void Initialize(bool initializeListsBelongingTo)
        {
            base.Initialize(initializeListsBelongingTo);

            mTexture = null;
            mScaleX = 1;
            mScaleY = 1;
            mScaleXVelocity = 0;
            mScaleYVelocity = 0;

            mVisible = true;
            mEmpty = true;


            Remove = null;

            mAnimate = false;

            Alpha = 1;
            Red = 0;
            Green = 0;
            Blue = 0;

            AlphaRate = 0;
            RedRate = 0;
            GreenRate = 0;
            BlueRate = 0;

            mCurrentChainIndex = 0;
            mCurrentFrameIndex = 0;

            mAnimationSpeed = 1;
            mJustChangedFrame = false;
            mJustCycled = false;
            mInstructions.Clear();


            PlatformSpecificInitialization();
            //           constantPixelSize = -1;
        }

        #endregion

        #region Public Methods


        /// <summary>
        /// Sets the ScaleY so that the ScaleX/ScaleY ratio is the same as the source image used for the Sprite's texture.
        /// </summary>
        public void SetScaleYRatioToX()
        {
            float widthToUse = mTexture.Width * (RightTextureCoordinate - LeftTextureCoordinate);
            float heightToUse = mTexture.Height * (BottomTextureCoordinate - TopTextureCoordinate);

            if (widthToUse != 0)
            {
                ScaleY = ScaleX * heightToUse / widthToUse;
            }
        }

        /// <summary>
        /// Sets the ScaleY so that the ScaleX/ScaleY ratio is the same as the source image used for the Sprite's texture.
        /// </summary>
        public virtual void SetScaleXRatioToY()
        {
            float widthToUse = mTexture.Width * (RightTextureCoordinate - LeftTextureCoordinate);
            float heightToUse = mTexture.Height * (BottomTextureCoordinate - TopTextureCoordinate);

            if (heightToUse != 0)
            {
                ScaleX = ScaleY * widthToUse / (float)heightToUse;
            }
        }

        public override void Pause(FlatRedBall.Instructions.InstructionList instructions)
        {
            FlatRedBall.Instructions.Pause.SpriteUnpauseInstruction instruction =
                new FlatRedBall.Instructions.Pause.SpriteUnpauseInstruction(this);

            instruction.Stop(this);

            instructions.Add(instruction);
        }

        /// <summary>
        /// Applies all velocities, rates, accelerations for real and relative values.
        /// If the Sprite is part of the SpriteManager (which is common) then this is automatically
        /// called.
        /// </summary>
        /// <param name="secondDifference">The number of seocnds that have passed since last frame.</param>
        /// <param name="secondDifferenceSquaredDividedByTwo">Precalculated (secondDifference * secondDifference)/2.0f for applying acceleration.</param>
        /// <param name="secondsPassedLastFrame">The number of seconds that passed last frame for calculating "real" values.</param>
        public override void TimedActivity(float secondDifference, double secondDifferenceSquaredDividedByTwo, float secondsPassedLastFrame)
        {
            base.TimedActivity(secondDifference, secondDifferenceSquaredDividedByTwo, secondsPassedLastFrame);

            if (mAlphaRate != 0.0f)
                Alpha += mAlphaRate * secondDifference;
            if (mRedRate != 0.0f)
                Red += mRedRate * secondDifference;
            if (mGreenRate != 0.0f)
                Green += mGreenRate * secondDifference;
            if (mBlueRate != 0.0f)
                Blue += mBlueRate * secondDifference;

            mScaleX += mScaleXVelocity * secondDifference;
            mScaleY += mScaleYVelocity * secondDifference;

        }


        public override void ForceUpdateDependenciesDeep()
        {
            base.ForceUpdateDependenciesDeep();
            SpriteManager.ManualUpdate(this);
        }

        /// <summary>
        /// Updates the sprite according to its current AnimationChain and AnimationFrame. Specifically this updates
        ///  - Texture
        ///  - Texture coordiantes
        ///  - Flip Horizontal (if IgnoreAnimationChainTextureFlip is true)
        ///  - Relative X and Y (if UseAnimationRelativePosition is true
        ///  - Executes AnimationFrame instructions
        ///  - Adjusts the size of the sprite if its TextureScale is greater than 0
        /// </summary>
        /// <remarks>
        /// This method is automatically called for sprites which are automatically updated (default) and which are using
        /// an AnimationChain. This can be manually called after assigning the AnimationFrame and AnimationChain.
        /// </remarks>
        public void UpdateToCurrentAnimationFrame()
        {
            if (mAnimationChains != null && mAnimationChains.Count > mCurrentChainIndex && mCurrentChainIndex != -1 &&
                mCurrentFrameIndex > -1 &&
                mCurrentFrameIndex < mAnimationChains[mCurrentChainIndex].Count)
            {
                var chain = mAnimationChains[mCurrentChainIndex];
                var frame = chain[mCurrentFrameIndex];

                // A color-skipped frame's own channels are ignored (the first frame is always a keyframe).
                bool applyColorChannels = !frame.SkipColorKeyframe || mCurrentFrameIndex == 0;
                UpdateToAnimationFrame(frame, applyColorChannels);
                ApplyKeyframeInterpolation(chain);
            }
        }

        public void UpdateToAnimationFrame(AnimationFrame frame)
        {
            UpdateToAnimationFrame(frame, true);
        }

        private void UpdateToAnimationFrame(AnimationFrame frame, bool applyColorChannels)
        {
            // Set the property so that any necessary values change:
            //				mTexture = mAnimationChains[mCurrentChainIndex][mCurrentFrameIndex].Texture;
            this.Texture = frame.Texture;
            this.Vertices[0].TextureCoordinate.X = frame.LeftCoordinate;
            this.Vertices[1].TextureCoordinate.X = frame.RightCoordinate;
            this.Vertices[2].TextureCoordinate.X = frame.RightCoordinate;
            this.Vertices[3].TextureCoordinate.X = frame.LeftCoordinate;

            this.Vertices[0].TextureCoordinate.Y = frame.TopCoordinate;
            this.Vertices[1].TextureCoordinate.Y = frame.TopCoordinate;
            this.Vertices[2].TextureCoordinate.Y = frame.BottomCoordinate;
            this.Vertices[3].TextureCoordinate.Y = frame.BottomCoordinate;

            if (mIgnoreAnimationChainTextureFlip == false)
            {
                mFlipHorizontal = frame.FlipHorizontal;
                mFlipVertical = frame.FlipVertical;
                mFlipDiagonal = frame.FlipDiagonal;
            }

            if (mUseAnimationRelativePosition)
            {
                RelativePosition.X = frame.RelativeX;
                RelativePosition.Y = frame.RelativeY;
            }

            ApplyAnimationFrameColor(frame, applyColorChannels);

            mAnimationFrameScaleX = frame.ScaleX;
            mAnimationFrameScaleY = frame.ScaleY;

            foreach (var instruction in frame.Instructions)
            {
                instruction.Execute();
            }

            UpdateScale();
        }

        /// <summary>
        /// For a chain that uses keyframe interpolation (a skip flag or a non-snap curve on any frame), applies
        /// the offset and color for the current moment of the animation. This runs every update, not only on
        /// frame change, so a glide moves the Sprite mid-frame. Chains without keyframe data are untouched.
        /// </summary>
        private void ApplyKeyframeInterpolation(AnimationChain chain)
        {
            if (mCurrentFrameIndex < 0 || mCurrentFrameIndex >= chain.Count || !chain.HasKeyframeData())
            {
                return;
            }

            double elapsedInFrame;
            if (chain.PingPong || chain.Reverse)
            {
                chain.GetPlaybackFrame(mTimeIntoAnimation % chain.PlaybackLength, out int playbackFrameIndex, out elapsedInFrame);
                if (playbackFrameIndex != mCurrentFrameIndex)
                {
                    elapsedInFrame = -1;
                }
            }
            else
            {
                elapsedInFrame = mTimeIntoAnimation - chain.GetTimeAtFrameIndex(mCurrentFrameIndex);
            }

            if (elapsedInFrame < 0 || elapsedInFrame > chain[mCurrentFrameIndex].FrameLength)
            {
                // The time isn't within the current frame (for example the frame was just set directly), so
                // the frame starts from its own value.
                elapsedInFrame = 0;
            }

            // AnimateSelf always wraps back to the first frame, so chains loop. A ping-pong turns around at its
            // ends instead of gliding from the last keyframe back to the first.
            bool loop = !chain.PingPong;

            if (mUseAnimationRelativePosition)
            {
                Vector2 offset = KeyframeEvaluator.EvaluateOffset(chain, loop, mCurrentFrameIndex, elapsedInFrame);
                RelativePosition.X = offset.X;
                RelativePosition.Y = offset.Y;
            }

            KeyframeColor color = KeyframeEvaluator.EvaluateColor(chain, loop, mCurrentFrameIndex, elapsedInFrame);
            if (color.Alpha.HasValue) this.Alpha = color.Alpha.Value / 255f;
            if (color.Red.HasValue) this.Red = color.Red.Value / 255f;
            if (color.Green.HasValue) this.Green = color.Green.Value / 255f;
            if (color.Blue.HasValue) this.Blue = color.Blue.Value / 255f;

            Vector2 scale = KeyframeEvaluator.EvaluateScale(chain, loop, mCurrentFrameIndex, elapsedInFrame);
            mAnimationFrameScaleX = scale.X;
            mAnimationFrameScaleY = scale.Y;
            UpdateScale();
        }

        /// <summary>
        /// Applies the optional per-frame color values (tint, alpha, color operation) from the AnimationFrame
        /// to this Sprite. Frames which carry no color data leave the Sprite's color completely untouched, so
        /// existing animations are unaffected.
        /// </summary>
        /// <param name="applyChannels">False for a color-skipped keyframe frame, whose own channels are ignored
        /// (only its color operation applies).</param>
        private void ApplyAnimationFrameColor(AnimationFrame frame, bool applyChannels)
        {
            if (!applyChannels)
            {
                if (frame.ColorOperation.HasValue)
                {
                    this.ColorOperation = frame.ColorOperation.Value;
                }
                return;
            }

            // Alpha is independent of the color operation - apply it whenever the frame specifies it.
            if (frame.Alpha.HasValue)
            {
                this.Alpha = frame.Alpha.Value;
            }

            if (frame.ColorOperation.HasValue)
            {
                this.ColorOperation = frame.ColorOperation.Value;

                // Unset channels resolve to the operation's identity value so a partially-specified tint
                // behaves predictably: Modulate (multiply) leaves a channel unchanged at 1, Add at 0.
                float identity = frame.ColorOperation.Value == Graphics.ColorOperation.Add ? 0f : 1f;

                this.Red = frame.Red ?? identity;
                this.Green = frame.Green ?? identity;
                this.Blue = frame.Blue ?? identity;
            }
            else
            {
                // No color operation specified: apply only the channels that are set, leaving the Sprite's
                // current ColorOperation and unspecified channels alone.
                if (frame.Red.HasValue) this.Red = frame.Red.Value;
                if (frame.Green.HasValue) this.Green = frame.Green.Value;
                if (frame.Blue.HasValue) this.Blue = frame.Blue.Value;
            }
        }

        public void ClearTimeRelatedStates()
        {
            mJustCycled = false;
            mJustChangedFrame = false;
        }

        #region XML Docs
        /// <summary>
        /// Returns a clone of this instance.
        /// </summary>
        /// <remarks>
        /// Attachments are not cloned.  The new clone
        /// will not have any parents or children.
        /// </remarks>
        /// <returns>The new clone.</returns>
        #endregion
        public Sprite Clone()
        {
            Sprite sprite = base.Clone<Sprite>();

            sprite.Texture = Texture;

            sprite.FlipHorizontal = FlipHorizontal;
            sprite.FlipVertical = FlipVertical;
            sprite.FlipDiagonal = FlipDiagonal;
            sprite.ColorOperation = mColorOperation;

            // Although the Scale has already been set at this point, set it again so that it will
            // override the PixelSize IF the PixelSize is being overridden by the current scale:
            sprite.ScaleX = ScaleX;
            sprite.ScaleY = ScaleY;

            sprite.TimeCreated = TimeManager.CurrentTime;

            sprite.mVertices = new SpriteVertex[4];
            for (int i = 0; i < 4; i++)
            {
                sprite.mVertices[i] = new SpriteVertex(mVertices[i]);
            }

            sprite.mVerticesForDrawing = new VertexPositionColorTexture[4];

            sprite.mAnimationChains = new AnimationChainList();
            for (int i = 0; i < mAnimationChains.Count; i++)
            {
                AnimationChain ac = mAnimationChains[i];
                sprite.mAnimationChains.Add(ac);
            }

            return sprite;
        }

        //[Obsolete("Do not use this!  This will go away.  Use the Entity pattern instead", error:true)]
        //public void CopyCustomBehaviorFrom(Sprite spriteToCopyFrom)
        //{
        //    if (spriteToCopyFrom.CustomBehavior != null)
        //    {
        //        this.CustomBehavior = null;
        //        CustomBehavior += spriteToCopyFrom.CustomBehavior;
        //    }
        //}





        private void PlatformSpecificInitialization()
        {

            mColorOperation = ColorOperation.Texture;
            mBlendOperation = BlendOperation.Regular;


            // This is needed because SpriteChains may
            // use particle Sprites which can screw up
            mVertices[0].TextureCoordinate.X = 0;
            mVertices[0].TextureCoordinate.Y = 0;
            mVertices[0].Scale = new Vector2(-1, 1);

            mVertices[1].TextureCoordinate.X = 1;
            mVertices[1].TextureCoordinate.Y = 0;
            mVertices[1].Scale = new Vector2(1, 1);

            mVertices[2].TextureCoordinate.X = 1;
            mVertices[2].TextureCoordinate.Y = 1;
            mVertices[2].Scale = new Vector2(1, -1);

            mVertices[3].TextureCoordinate.X = 0;
            mVertices[3].TextureCoordinate.Y = 1;
            mVertices[3].Scale = new Vector2(-1, -1);

            //CustomBehavior = null;
        }



#if !MONOGAME
        #region IMouseOver
        bool IMouseOver.IsMouseOver(Cursor cursor)
        {
            return cursor.IsOn3D(this);
        }

        public bool IsMouseOver(Cursor cursor, Layer layer)
        {
            return cursor.IsOn3D(this, layer);
        }
        #endregion
#endif


        public override string ToString()
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();

            sb.Append(base.ToString());
            if (Texture != null)
                sb.Append("\nTexture: ").Append(this.Texture.Name);
            sb.Append("\nVisible: ").Append(Visible.ToString());

            return sb.ToString();
        }

        #endregion

        #region Private Methods

        private void UpdateScale()
        {
            if (mPixelSize > 0 && mTexture != null)
            {
                float scaleX = mTexture.Width * mPixelSize * (mVertices[1].TextureCoordinate.X - mVertices[0].TextureCoordinate.X);
                float scaleY = mTexture.Height * mPixelSize * (mVertices[2].TextureCoordinate.Y - mVertices[1].TextureCoordinate.Y);

                // A diagonal flip transposes the texture region, so what was its width is now the Sprite's height.
                // The animation frame's scale multiplies the result; the Sprite is centered, so it scales about
                // the frame center, and a negative multiplier mirrors the quad.
                mScaleX = (mFlipDiagonal ? scaleY : scaleX) * mAnimationFrameScaleX;
                mScaleY = (mFlipDiagonal ? scaleX : scaleY) * mAnimationFrameScaleY;
            }
        }

        #endregion

        #endregion

        #region IVisible implementation



        IVisible IVisible.Parent
        {
            get
            {
                return mParent as IVisible;
            }
        }

        public bool AbsoluteVisible
        {
            get
            {
                if (!mVisible)
                {
                    return false; // Early out
                }

                // The sprite is visible but we have to check the parent
                IVisible iVisibleParent = mParent as IVisible; // Avoid the property here
                return iVisibleParent == null || IgnoresParentVisibility || iVisibleParent.AbsoluteVisible;
            }
        }

        public bool IgnoresParentVisibility
        {
            get;
            set;
        }

        #endregion

        #region Animation

        public async Task PlayAnimationsAsync(params string[] animations)
        {
            if(animations.Length > 0)
            {
                this.Animate = true;
            }
            foreach(var animation in animations)
            {
                CurrentChainName = animation;

                if(CurrentChain == null)
                {
                    throw new InvalidOperationException($"Could not set the current chain to {animation} because this animation does not exist");
                }
                // This should not try/catch. If it does, then any caller will continue after it's finished, causing additional logic to run after a screen has ended:
                //try
                //{
                    await TimeManager.DelaySeconds(CurrentChain.TotalLength);
                //}
                //catch (TaskCanceledException) { return; }
            }
        }

        public async Task PlayAnimationsAsync(CancellationToken cancellationToken, params string[] animations)
        {
            if (animations.Length > 0)
            {
                this.Animate = true;
            }
            foreach (var animation in animations)
            {
                CurrentChainName = animation;

                if (CurrentChain == null)
                {
                    throw new InvalidOperationException($"Could not set the current chain to {animation} because this animation does not exist");
                }
                // This should not try/catch. If it does, then any caller will continue after it's finished, causing additional logic to run after a screen has ended:
                //try
                //{
                await TimeManager.DelaySeconds(CurrentChain.TotalLength, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                //}
                //catch (TaskCanceledException) { return; }
            }
        }

#if DEBUG
        double lastTimeAnimated= 0;
#endif
        /// <summary>
        /// Performs the every-frame logic for updating the current AnimationFrame index.  If the
        /// Sprite is part of the SpriteManager then this is automatically called.
        /// </summary>
        /// <param name="currentTime">The number of seconds that have passed since the game has started running.</param>
        public void AnimateSelf(double currentTime)
        {
#if DEBUG
            if(lastTimeAnimated > 0 && lastTimeAnimated == TimeManager.CurrentTime)
            {
                int m = 3;
            }

            lastTimeAnimated = TimeManager.CurrentTime;
#endif
            mJustChangedFrame = false;
            mJustCycled = false;
            if (mAnimate == false || mCurrentChainIndex == -1 || mAnimationChains.Count == 0 || mCurrentChainIndex >= mAnimationChains.Count || mAnimationChains[mCurrentChainIndex].Count == 0) return;

            int frameBefore = mCurrentFrameIndex;

            // June 10, 2011
            // A negative animation speed should cause the animation to play in reverse
            //Removed the System.Math.Abs on the mAnimationSpeed variable to restore the correct behaviour.
            //double modifiedTimePassed = TimeManager.SecondDifference * System.Math.Abs(mAnimationSpeed);
            double modifiedTimePassed = TimeManager.SecondDifference * mAnimationSpeed;

            mTimeIntoAnimation += modifiedTimePassed;

            AnimationChain animationChain = mAnimationChains[mCurrentChainIndex];

            mTimeIntoAnimation = MathFunctions.Loop(mTimeIntoAnimation, animationChain.PlaybackLength, out mJustCycled);

            UpdateFrameBasedOffOfTimeIntoAnimation();

            if (mCurrentFrameIndex != frameBefore)
            {
                UpdateToCurrentAnimationFrame();
                mJustChangedFrame = true;
            }
            else
            {
                ApplyKeyframeInterpolation(animationChain);
            }
        }

        /// <summary>
        /// Clears all references to AnimationChains and sets the Animate property to false.
        /// </summary>
        public void ClearAnimationChains()
        {
            mAnimate = false;
            mCurrentChainIndex = -1;

            mAnimationChains.Clear();
        }

        /// <summary>
        /// Removes the AnimationChain from the Sprite's internal AnimationChain List.
        /// </summary>
        /// <remarks>
        /// If the chainToRemove is also the CurrentChain, the animate field
        /// is set to false.
        /// </remarks>
        /// <param name="chainToRemove">The AnimationChain to remove.</param>
        public void RemoveAnimationChain(AnimationChain chainToRemove)
        {
            int index = mAnimationChains.IndexOf(chainToRemove);

            if (mAnimationChains.Contains(chainToRemove))
            {
                mAnimationChains.Remove(chainToRemove);
            }
            if (index == mCurrentChainIndex)
            {
                mCurrentChainIndex = -1;
                mAnimate = false;
            }
        }

        /// <summary>
        /// Sets the argument chainToSet as the animationChain. If the argument chainToSet is not
        /// part of the Sprite's internal list of AnimationChains, it is added.
        /// </summary>
        /// <remarks>
        /// This differs from FlatRedBall MDX - this method on FlatRedBall MDX does not add the argument
        /// AnimationChain to the Sprite's internal list.
        /// <para>
        /// This does not set any animation-related properties, but it does set the current
        /// texture to the current frame's texture.  Therefore, it is still necessary to set Animate to true.
        /// </para>
        /// </remarks>
        /// <param name="chainToSet">The AnimationChain to set as the current AnimationChain.  This is
        /// added to the internal AnimationChains property if it is not already there.</param>
        public void SetAnimationChain(AnimationChain chainToSet)
        {
            if (chainToSet != null)
            {
                int index = mAnimationChains.IndexOf(chainToSet);
                if (index != -1)
                    mCurrentChainIndex = index;
                else
                {
                    mAnimationChains.Add(chainToSet);
                    mCurrentChainIndex = mAnimationChains.Count - 1;
                }

                mTimeIntoAnimation = 0;
                mCurrentFrameIndex = 0;
                UpdateToCurrentAnimationFrame();
            }
        }

        public void SetAnimationChain(AnimationChain chainToSet, double timeIntoAnimation)
        {
            if (chainToSet != null)
            {
                mCurrentFrameIndex = 0;
                SetAnimationChain(chainToSet);

                mTimeIntoAnimation = timeIntoAnimation;

                UpdateFrameBasedOffOfTimeIntoAnimation();
            }
        }

        /// <summary>
        /// Updates the shapes in the argument ICollidable to match the shapes in the Sprite's current frame. If the
        /// Sprite does not have a frame, or if the frame does not have shapes, then this method makes no changes to the
        /// argument ICollidable.
        /// </summary>
        /// <param name="collidable">The collidable to update.</param>
        /// <param name="createMissingShapes">Whether shapes that are part of the animation but not part of the
        /// collidable.Collision should be created and added.</param>
        public void SetCollisionFromAnimation(ICollidable collidable, bool createMissingShapes = false)
        {
            CurrentFrame?.ShapeCollectionSave?.SetValuesOn(collidable.Collision, this.TopParent, createMissingShapes);
        }

        /// <summary>
        /// Updates named shapes that are children of the argument container to match the shapes in the Sprite's
        /// current frame. Unlike SetCollisionFromAnimation, this does not require container to be ICollidable - it
        /// works on any entity. A shape that already exists as a child only has its values updated; its Collision
        /// membership (if any) is left exactly as it already was. A newly-created shape is always attached as a
        /// child, and is also added to container.Collision if container is ICollidable - so on an ICollidable
        /// entity this behaves the same as SetCollisionFromAnimation, while also working on entities that aren't
        /// ICollidable (where new shapes are attached as plain, non-colliding children). If the Sprite does not
        /// have a frame, or if the frame does not have shapes, then this method makes no changes.
        /// </summary>
        /// <param name="container">The PositionedObject whose children are searched for matching shapes, and which
        /// newly-created shapes are attached to (and added to Collision, if container is ICollidable).</param>
        /// <param name="createMissingShapes">Whether shapes that are part of the animation but not already a child
        /// of container should be created and attached.</param>
        public void SyncShapesFromAnimation(PositionedObject container, bool createMissingShapes = false)
        {
            CurrentFrame?.ShapeCollectionSave?.SetValuesOn(container, createMissingShapes);
        }

        /// <summary>
        /// Sets the current AnimationChain by name and keeps the CurrentFrame the same.
        /// </summary>
        /// <remarks>
        /// This method assumes that the Sprite contains a reference to an AnimationChain with the name matching chainToSet.  Passing a
        /// name that is not found in the Sprite's AnimationChainArray will not cause any changes.
        ///
        /// <para>This method will keep the CurrentFrame property the same (unless it exceeds the bounds of the new AnimationChain).  In the
        /// case that the CurrentFrame is greater than the bounds of the new AnimationChain, the animation will cycle back to the beginning.
        /// The animate field is not changed to true if it is false.</para>
        /// <seealso cref="FRB.Sprite.AnimationChains"/>
        /// </remarks>
        /// <param name="chainToSet">The name of the AnimationChain to set as current.</param>
        [Obsolete("Use the CurrentChainName Property instead of this method")]
        public void SetAnimationChain(string chainToSet)
        {
            CurrentChainName = chainToSet;
        }

        public string GetAnimationInformation()
        {
            StringBuilder stringBuilder = new StringBuilder();
            stringBuilder.Append("Animate: ").AppendLine(mAnimate.ToString());
            if (CurrentChain != null)
                stringBuilder.Append("CurrentChain: ").AppendLine(CurrentChain.Name);
            else
                stringBuilder.Append("CurrentChain: <null>");

            stringBuilder.Append("CurrentFrameIndex: ").AppendLine(CurrentFrameIndex.ToString());

            stringBuilder.Append("Time Into Animation: ").AppendLine(mTimeIntoAnimation.ToString());

            return stringBuilder.ToString();


        }

        void UpdateFrameBasedOffOfTimeIntoAnimation()
        {
            if (double.IsPositiveInfinity(mTimeIntoAnimation))
            {
                mTimeIntoAnimation = 0;
            }
            double timeIntoAnimation = mTimeIntoAnimation;

            // Not sure how this can happen, but we want to make sure the engine doesn't freeze if it does

            if (timeIntoAnimation < 0)
            {
                throw new ArgumentException("The timeIntoAnimation argument must be 0 or positive");
            }
            else if (CurrentChain != null && CurrentChain.Count > 1)
            {
                double totalChainTime = 0;
                for (int i = 0; i < CurrentChain.Count; i++)
                {
                    totalChainTime += CurrentChain[i].FrameLength;
                }

                if (totalChainTime <= 0)
                {
                    // Every frame has 0 (or negative) length, so there's no way to advance
                    // through the animation based on time. Avoid an infinite loop below.
                    mCurrentFrameIndex = 0;
                    mTimeIntoAnimation = 0;
                    return;
                }

                if (CurrentChain.PingPong || CurrentChain.Reverse)
                {
                    CurrentChain.GetPlaybackFrame(timeIntoAnimation % CurrentChain.PlaybackLength, out int playbackFrameIndex, out _);
                    mCurrentFrameIndex = playbackFrameIndex;
                    return;
                }

                // Bound the number of loop iterations to the number of frames by wrapping
                // timeIntoAnimation into a single pass through the chain up front.
                timeIntoAnimation %= totalChainTime;

                int frameIndex = 0;
                for (int i = 0; i < CurrentChain.Count; i++)
                {
                    double frameTime = CurrentChain[frameIndex].FrameLength;

                    if (timeIntoAnimation < frameTime)
                    {
                        break;
                    }
                    else
                    {
                        timeIntoAnimation -= frameTime;

                        frameIndex = (frameIndex + 1) % CurrentChain.Count;
                    }
                }
                mCurrentFrameIndex = frameIndex;
            }
        }

        void UpdateTimeBasedOffOfAnimationFrame()
        {
            int animationFrame = mCurrentFrameIndex;

            if (animationFrame < 0)
            {
                throw new ArgumentException("The animationFrame argument must be 0 or positive");
            }
            else if (CurrentChain != null && CurrentChain.Count > 1)
            {
                mTimeIntoAnimation = 0.0f;
                //update to the correct time for this frame
                if (CurrentChain.Reverse)
                {
                    // The first half plays the forward timeline mirrored, so the frames after this one come first.
                    for (int x = mCurrentFrameIndex + 1; x < CurrentChain.Count; x++)
                    {
                        mTimeIntoAnimation += CurrentChain[x].FrameLength;
                    }
                }
                else
                {
                    for (int x = 0; x < mCurrentFrameIndex && x < CurrentChain.Count; x++)
                    {
                        mTimeIntoAnimation += CurrentChain[x].FrameLength;
                    }
                }
            }
        }
        #endregion

        #region IAnimatable implementation


        void IAnimatable.PlayAnimation(string animationName)
        {
            this.CurrentChainName = animationName;
            Animate = true;
        }

        bool IAnimatable.HasAnimation(string animationName)
        {
            if (AnimationChains == null)
            {
                return false;
            }

            for (int i = 0; i < AnimationChains.Count; i++)
            {
                if (AnimationChains[i].Name == animationName)
                {
                    return true;
                }
            }
            return false;
        }

        bool IAnimatable.IsPlayingAnimation(string animationName)
        {
            return this.Animate && CurrentChainName == animationName;
        }

        bool IAnimatable.DidAnimationFinishOrLoop => JustCycled;

        #endregion
    }
}
