using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.Xna.Framework.Input;

namespace FlatRedBall.Input
{
    public class KeyboardStateProcessor
    {
        KeyboardState mLastFrameKeyboardState = new KeyboardState();
        KeyboardState mKeyboardState;

        public bool AnyKeyPushed()
        {
            return GetKeyPushed() != null;
        }

        public Keys? GetKeyPushed()
        { 
            // loop through all pressed keys...
            for(int i= 0; i < Keyboard.NumberOfKeys; i++)
            {
                // And see if it's pushed (was not down this frame, is down this frame)
                if(KeyPushed((Keys)i))
                {
                    // if so, we can return true
                    return (Keys)i;
                }
            }
            return null;
        }

        /// <summary>
        /// Clears the keyboard states, simulating the keyboard
        /// not having any values down or pressed
        /// </summary>
        public void Clear()
        {
            mKeyboardState = new KeyboardState();
            mLastFrameKeyboardState = new KeyboardState();
        }

        public bool IsKeyDown(Keys key)
        {
            return mKeyboardState.IsKeyDown(key);
        }

        public bool KeyPushed(Keys key)
        {
            return mKeyboardState.IsKeyDown(key) &&
                !mLastFrameKeyboardState.IsKeyDown(key);
        }



        public bool KeyReleased(Keys key)
        {
            return mLastFrameKeyboardState.IsKeyDown(key) &&
                !mKeyboardState.IsKeyDown(key);
        }

        public void Update(bool useCurrentKeyboardStateAsLast = false)
        {
            Update(Microsoft.Xna.Framework.Input.Keyboard.GetState(), useCurrentKeyboardStateAsLast);
        }

        // Same as Update(bool), but with the new state supplied (hardware or injected) instead of read from the keyboard.
        internal void Update(KeyboardState newState, bool useCurrentKeyboardStateAsLast)
        {
            if(useCurrentKeyboardStateAsLast)
            {
                // this prevents pushes from happening
                mKeyboardState = newState;
                mLastFrameKeyboardState = mKeyboardState;
            }
            else
            {
                mLastFrameKeyboardState = mKeyboardState;
                mKeyboardState = newState;
            }
        }

    }
}
