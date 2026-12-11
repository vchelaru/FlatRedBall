$GLUE_VERSIONS$
using FlatRedBall.Audio;
using System;
using System.IO;
#if !WEB
using NAudio.Wave;
using NAudio.Utils;
#if NET9_0_OR_GREATER
using NAudio.MacOS.AudioToolbox;
using NAudio.Wave.Alsa;
using NAudio.Wave.SampleProviders;
using NLayer.NAudioSupport;
#endif
#endif

namespace FlatRedBall.NAudio
{
#if !WEB

    // net9.0+ games get NAudio 3, which splits playback and decoding per OS (the NAudio plugin adds
    // NAudio.Core, NAudio.WinMM, NAudio.MacOS, NAudio.Alsa and NLayer.NAudioSupport). Older games stay on
    // NAudio 2.1, which plays on Windows only. Nothing here may need the player to install anything.
    public class NAudio_Song : IDisposable
#if ISongInFrb
        , ISong
#endif
    {
        public bool IsDisposed { get; private set; }
#if NET9_0_OR_GREATER
        WaveStream reader;
        IWavePlayer waveOut;
        VolumeSampleProvider volumeProvider;
#else
        AudioFileReader reader;

        WaveOutEvent waveOut;
#endif
        LoopStream loopStream;

        public event EventHandler PlaybackStopped;
        public event EventHandler Looped;

        //public float LoopStartSeconds
        //{
        //    get
        //    {
        //        return BytesToSeconds(loopStream.LoopStartBytes);
        //    }
        //}

        //public int LoopStartBytes
        //{
        //    get => loopStream.LoopStartBytes;
        //    set
        //    {
        //        loopStream.LoopStartBytes = value;
        //    }
        //}

        //public int LoopEndBytes
        //{
        //    get => loopStream.LoopEndBytes;
        //    set
        //    {
        //        loopStream.LoopEndBytes = value;
        //    }
        //}

        public bool IsPlaying
        {
            get
            {
                return
                    waveOut != null &&
                    waveOut.PlaybackState == PlaybackState.Playing;
            }
        }

        float volume = 1;
        public float Volume
        {
            get => volume;
            set
            {
                // prevent it from going negative. Although technically supported, it's confusing...
                volume = System.Math.Max(value, 0);
#if NET9_0_OR_GREATER
                if (volumeProvider != null)
                {
                    volumeProvider.Volume = volume;
                }
#else
                if (reader != null)
                {
                    reader.Volume = volume;
                }
#endif
            }
        }
        public bool IsRepeating
        {
            get => this.loopStream.EnableLooping;
            set
            {
                this.loopStream.EnableLooping = value;
            }
        }

        public string Name { get; set; }

        public NAudio_Song(string fileName)
        {
            var fullFile = fileName;
            if (FlatRedBall.IO.FileManager.IsRelative(fullFile))
            {
                fullFile = FlatRedBall.IO.FileManager.RelativeDirectory + fileName;
            }
            var extension = FlatRedBall.IO.FileManager.GetExtension(fullFile);
            if (extension == "mp3")
            {
#if DEBUG
                if(!System.IO.File.Exists(fullFile))
                {
                    throw new FileNotFoundException($"Could not find NAudio song file: {fullFile}");
                }
#endif
#if NET9_0_OR_GREATER
                this.reader = CreateReader(fullFile);
#else
                this.reader = new AudioFileReader(fullFile);
#endif
                loopStream = new LoopStream(reader);
            }
            else
            {
                throw new NotImplementedException($"The extension {extension} is not supported");
            }

            loopStream.Looped += (not, used) => Looped?.Invoke(this, null);

            this.Name = fileName;

#if NET9_0_OR_GREATER
            volumeProvider = new VolumeSampleProvider(loopStream.ToSampleProvider());
            volumeProvider.Volume = volume;
            waveOut = CreateOutputDevice();
            waveOut.Init(volumeProvider);
#else
            waveOut = new WaveOutEvent();
            waveOut.Init(loopStream);
#endif
            waveOut.PlaybackStopped += WaveOut_PlaybackStopped;
        }

#if NET9_0_OR_GREATER
        static WaveStream CreateReader(string fullFile)
        {
            if (OperatingSystem.IsWindows())
            {
                // The same ACM decoder AudioFileReader uses for mp3, without the NAudio meta-package.
                return new Mp3FileReaderBase(fullFile, waveFormat => new AcmMp3FrameDecompressor(waveFormat));
            }
            if (OperatingSystem.IsMacOS())
            {
                // Apple's own decoder (Extended Audio File Services), part of macOS.
                return ExtendedAudioFileReaderFromURL.CreateFromFile(fullFile, new ExtendedAudioFileReaderSettings());
            }
            // NLayer is a fully managed decoder. The libsndfile that the Steam Linux Runtime ships
            // (1.0.x) cannot decode mp3, and players must never have to install a library.
            return new Mp3FileReaderBase(fullFile, waveFormat => new Mp3FrameDecompressor(waveFormat));
        }

        static IWavePlayer CreateOutputDevice()
        {
            if (OperatingSystem.IsWindows())
            {
                // NAudio 3 renamed WaveOutEvent to WaveOut.
                return new WaveOut();
            }
            if (OperatingSystem.IsMacOS())
            {
                return new CoreAudioPlayer();
            }
            if (OperatingSystem.IsLinux())
            {
                return new AlsaOut();
            }
            throw new PlatformNotSupportedException("NAudio_Song plays on Windows, macOS and Linux only.");
        }
#endif

        private void WaveOut_PlaybackStopped(object sender, StoppedEventArgs e)
        {
            PlaybackStopped?.Invoke(this, null);
        }

        public void Play()
        {
            CheckDisposed();
            this.waveOut.Play();
        }

        private void CheckDisposed()
        {
            if (IsDisposed)
            {
                throw new InvalidOperationException($"The NAudio_Song {Name} is disposed, so it cannot be played.");
            }
        }

        public void StartOver()
        {
            CheckDisposed();

            if (reader != null)
            {
                this.reader.Position = 0;
            }
            this.waveOut.Play();
        }

        private void TryDisposeContainedObjects()
        {

            bool needsToDispose = waveOut != null;

            if (needsToDispose)
            {
                waveOut?.Dispose();
                reader?.Dispose();
                loopStream?.Dispose();
                waveOut = null;
                reader = null;
                loopStream = null;
            }
        }

        public void Stop()
        {
            if (waveOut != null)
            {
                waveOut.Stop();
            }
        }

        public void Dispose()
        {
            TryDisposeContainedObjects();

            IsDisposed = true;
        }

        public TimeSpan Position
        {
            get
            {
                //var rawPosition = (float) loopStream..GetPositionTimeSpan().TotalSeconds;
                //loopStream.Position 

                // This returns the position read in the stream, but not how far
                // the song has played:
                //var loopPositionBytes = loopStream.Position;
                //return BytesToSeconds(loopPositionBytes);

#if NET9_0_OR_GREATER
                // AlsaOut does not report a playback position, so fall back to how far the reader has read.
                var positionSource = waveOut as IWavePosition;
                var rawPosition = positionSource != null
                    ? (float)positionSource.GetPositionTimeSpan().TotalSeconds
                    : (float)reader.CurrentTime.TotalSeconds;
#else
                var rawPosition = (float)waveOut.GetPositionTimeSpan().TotalSeconds;
#endif
                return TimeSpan.FromSeconds(rawPosition % Duration.TotalSeconds);
            }
            set
            {
#if NET9_0_OR_GREATER
                // The device plays float samples while the reader may decode to 16-bit PCM, so seek in the
                // reader's own format.
                var format = reader.WaveFormat;
                var bytes = (long)(value.TotalSeconds * format.AverageBytesPerSecond);
                reader.Position = bytes - bytes % format.BlockAlign;
#else
                var bytes = SecondsToBytes((float)value.TotalSeconds);
                loopStream.Position = bytes;
#endif
            }
        }

        private float BytesToSeconds(long bytes)
        {
            var timespan = TimeSpan.FromMilliseconds(
                (double)(bytes /
                (waveOut.OutputWaveFormat.Channels * waveOut.OutputWaveFormat.BitsPerSample / 8)) * 1000.0 / (double)waveOut.OutputWaveFormat.SampleRate);

            return (float)timespan.TotalSeconds;
        }

        private long SecondsToBytes(float seconds)
        {
            return (long)((seconds * (float)waveOut.OutputWaveFormat.SampleRate * (waveOut.OutputWaveFormat.Channels * waveOut.OutputWaveFormat.BitsPerSample / 8)));
        }

        public TimeSpan Duration => reader.TotalTime;
    }


#endif
}
