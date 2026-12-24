// Copyright 2022-present Etherna SA
// This file is part of Etherna Video Importer.
// 
// Etherna Video Importer is free software: you can redistribute it and/or modify it under the terms of the
// GNU Affero General Public License as published by the Free Software Foundation,
// either version 3 of the License, or (at your option) any later version.
// 
// Etherna Video Importer is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY;
// without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
// See the GNU Affero General Public License for more details.
// 
// You should have received a copy of the GNU Affero General Public License along with Etherna Video Importer.
// If not, see <https://www.gnu.org/licenses/>.

using System;
using System.Diagnostics;
using System.IO;

namespace Etherna.VideoImporter
{
    /// <summary>
    /// Small media files generated with FFmpeg, each one at its first use
    /// </summary>
    public sealed class FFmpegSamplesFixture : IDisposable
    {
        // Fields.
        private readonly Lazy<string> audioPath;
        private readonly Lazy<string> audioWithCoverPath;
        private readonly Lazy<string> highFrameRateVideoPath;
        private readonly Lazy<string> hlsVideoWithAudioInsidePath;
        private readonly Lazy<string> hlsVideoWithLateAudioPath;
        private readonly Lazy<string> hlsVideoWithTwoAudioGroupsPath;
        private readonly Lazy<string> longVideoPath;
        private readonly Lazy<string> lowResolutionVideoPath;
        private readonly Lazy<string> oddHeightVideoPath;
        private readonly TempDirectory tempDirectory = new();
        private readonly Lazy<string> threeSegmentsVideoPath;
        private readonly Lazy<string> variableFrameRateVideoPath;
        private readonly Lazy<string> videoPath;
        private readonly Lazy<string> videoWithSubtitlesPath;
        private readonly Lazy<string> videoWithoutAudioPath;

        // Constructor and dispose.
        public FFmpegSamplesFixture()
        {
            audioPath = new(CreateAudio);
            audioWithCoverPath = new(CreateAudioWithCover);
            highFrameRateVideoPath = new(() => CreateVideo("high-frame-rate.mp4", 320, 240, false, 1, 300));
            hlsVideoWithAudioInsidePath = new(() => CreateHlsVideo(
                "hls-audio-inside",
                [
                    "-f", "lavfi", "-i", "testsrc=size=640x360:rate=10:duration=2",
                    "-f", "lavfi", "-i", "sine=frequency=440:duration=2",
                    "-map", "0:v", "-map", "0:v", "-map", "1:a", "-map", "1:a",
                    "-s:v:0", "320x180", "-s:v:1", "640x360"
                ],
                "v:0,a:0,name:180p v:1,a:1,name:360p"));
            hlsVideoWithLateAudioPath = new(() => CreateHlsVideo(
                "hls-late-audio",
                [
                    "-f", "lavfi", "-i", "testsrc=size=640x360:rate=10:duration=2",
                    "-itsoffset", "1", "-f", "lavfi", "-i", "sine=frequency=440:duration=1",
                    "-map", "0:v", "-map", "1:a"
                ],
                "a:0,agroup:audio,default:yes,name:audio v:0,agroup:audio,name:360p"));
            hlsVideoWithTwoAudioGroupsPath = new(() => CreateHlsVideo(
                "hls-two-audio-groups",
                [
                    "-f", "lavfi", "-i", "testsrc=size=640x360:rate=10:duration=2",
                    "-f", "lavfi", "-i", "sine=frequency=440:duration=2",
                    "-map", "0:v", "-map", "0:v", "-map", "1:a", "-map", "1:a",
                    "-s:v:0", "320x180", "-s:v:1", "640x360",
                    "-ac:a:0", "1", "-ac:a:1", "2"
                ],
                "a:0,agroup:mono,default:yes,name:audio-mono a:1,agroup:stereo,default:yes,name:audio-stereo " +
                "v:0,agroup:mono,name:180p v:1,agroup:stereo,name:360p"));
            longVideoPath = new(CreateLongVideo);
            lowResolutionVideoPath = new(() => CreateVideo("low-resolution.mp4", 320, 240, true));
            oddHeightVideoPath = new(CreateOddHeightVideo);
            threeSegmentsVideoPath = new(() => CreateVideo("three-segments.mp4", 640, 360, true, 14, 30));
            variableFrameRateVideoPath = new(CreateVariableFrameRateVideo);
            videoPath = new(() => CreateVideo("video.mp4", 1280, 720, true));
            videoWithSubtitlesPath = new(CreateVideoWithSubtitles);
            videoWithoutAudioPath = new(() => CreateVideo("without-audio.mp4", 640, 360, false));
        }

        public void Dispose() => tempDirectory.Dispose();

        // Properties.
        /// <summary>An audio only file of 2 seconds</summary>
        public string AudioPath => audioPath.Value;

        /// <summary>
        /// An audio file of 2 seconds with a 320x240 cover picture: a video stream of one frame, which FFprobe gives
        /// no average frame rate of, and as base one the 90000 frames per second of its time base
        /// </summary>
        public string AudioWithCoverPath => audioWithCoverPath.Value;

        /// <summary>A 320x240 video of 1 second at 300 frames per second, without any audio track</summary>
        public string HighFrameRateVideoPath => highFrameRateVideoPath.Value;

        /// <summary>
        /// The master playlist of an HLS video of 2 seconds, whose streams have their audio inside: a 320x180 one and
        /// a 640x360 one, in this order
        /// </summary>
        public string HlsVideoWithAudioInsidePath => hlsVideoWithAudioInsidePath.Value;

        /// <summary>
        /// The master playlist of a 640x360 HLS video of 2 seconds, with its audio in a rendition that starts 1 second
        /// after the video, and lasts 1 second
        /// </summary>
        public string HlsVideoWithLateAudioPath => hlsVideoWithLateAudioPath.Value;

        /// <summary>
        /// The master playlist of an HLS video of 2 seconds, with its audio in the renditions of two groups: a 320x180
        /// stream that plays with a mono audio, and a 640x360 one that plays with a stereo audio. The lowest stream
        /// and its group are the first ones of the playlist
        /// </summary>
        public string HlsVideoWithTwoAudioGroupsPath => hlsVideoWithTwoAudioGroupsPath.Value;

        /// <summary>A 128x72 video of 100 hours at a frame every 10 seconds, without any audio track</summary>
        public string LongVideoPath => longVideoPath.Value;

        /// <summary>A 320x240 video of 2 seconds, with an audio track</summary>
        public string LowResolutionVideoPath => lowResolutionVideoPath.Value;

        /// <summary>A 320x239 MPEG-4 video of 2 seconds, without any audio track</summary>
        public string OddHeightVideoPath => oddHeightVideoPath.Value;

        /// <summary>
        /// A 640x360 video of 14 seconds at 30 frames per second, with an audio track: three HLS segments of 6 seconds
        /// at most. At that rate SVT-AV1 puts a key frame every 5.3 seconds by itself
        /// </summary>
        public string ThreeSegmentsVideoPath => threeSegmentsVideoPath.Value;

        /// <summary>
        /// A 640x360 video of 14 seconds, without any audio track, at 10 frames per second for 7 seconds and at 30
        /// for the other 7: 20 on average
        /// </summary>
        public string VariableFrameRateVideoPath => variableFrameRateVideoPath.Value;

        /// <summary>A 1280x720 video of 2 seconds, with an audio track</summary>
        public string VideoPath => videoPath.Value;

        /// <summary>A 640x360 matroska video of 2 seconds, with an english and an italian subtitle track</summary>
        public string VideoWithSubtitlesPath => videoWithSubtitlesPath.Value;

        /// <summary>A 640x360 video of 2 seconds, without any audio track</summary>
        public string VideoWithoutAudioPath => videoWithoutAudioPath.Value;

        // Methods.
        /// <summary>
        /// Create an image of two colored halves, in the format of the extension of its path
        /// </summary>
        public static string CreateImage(
            string filePath,
            int width,
            int height,
            string leftColor = "orange",
            string rightColor = "darkslateblue")
        {
            RunFFmpeg(
            [
                "-f", "lavfi",
                "-i", $"color=c={rightColor}:s={width}x{height},drawbox=w=iw/2:h=ih:color={leftColor}:t=fill",
                "-frames:v", "1",
                filePath
            ]);
            return filePath;
        }

        // Helpers.
        private string CreateAudio()
        {
            var filePath = tempDirectory.GetPath("audio.m4a");
            RunFFmpeg(["-f", "lavfi", "-i", "sine=frequency=440:duration=2", "-c:a", "aac", filePath]);
            return filePath;
        }

        private string CreateAudioWithCover()
        {
            var filePath = tempDirectory.GetPath("audio-with-cover.m4a");
            RunFFmpeg(
            [
                "-f", "lavfi", "-i", "sine=frequency=440:duration=2",
                "-f", "lavfi", "-i", "testsrc=size=320x240:rate=1:duration=1",
                "-map", "0:a", "-map", "1:v",
                "-c:a", "aac",
                "-c:v", "mjpeg", "-disposition:v:0", "attached_pic",
                filePath
            ]);
            return filePath;
        }

        /// <summary>
        /// Create an HLS video in a directory of its own, each stream in the directory of its name
        /// </summary>
        /// <param name="name">The name of the directory</param>
        /// <param name="streamsArgs">The inputs, and the streams mapped from them</param>
        /// <param name="streamMap">The streams of the video, as the HLS muxer of FFmpeg takes them</param>
        /// <returns>The path of the master playlist</returns>
        private string CreateHlsVideo(string name, string[] streamsArgs, string streamMap)
        {
            var directoryPath = tempDirectory.GetPath(name);
            RunFFmpeg(
            [
                .. streamsArgs,
                "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p",
                "-c:a", "aac",
                "-f", "hls", "-hls_time", "6", "-hls_playlist_type", "vod",
                "-hls_segment_filename", Path.Combine(directoryPath, "%v/%d.ts"),
                "-var_stream_map", streamMap,
                "-master_pl_name", "master.m3u8",
                Path.Combine(directoryPath, "%v/playlist.m3u8")
            ]);
            return Path.Combine(directoryPath, "master.m3u8");
        }

        private string CreateLongVideo()
        {
            var filePath = tempDirectory.GetPath("long.mp4");
            RunFFmpeg(
            [
                "-f", "lavfi", "-i", "color=size=128x72:rate=1/10:duration=360000",
                "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p",
                filePath
            ]);
            return filePath;
        }

        private string CreateOddHeightVideo()
        {
            //H.264 has no odd height with chroma subsampling: the source is encoded with another codec
            var filePath = tempDirectory.GetPath("odd-height.mp4");
            RunFFmpeg(
            [
                "-f", "lavfi", "-i", "testsrc=size=320x239:rate=10:duration=2",
                "-c:v", "mpeg4", "-pix_fmt", "yuv420p",
                filePath
            ]);
            return filePath;
        }

        private string CreateVariableFrameRateVideo()
        {
            var filePath = tempDirectory.GetPath("variable-frame-rate.mp4");
            RunFFmpeg(
            [
                "-f", "lavfi", "-i", "testsrc=size=640x360:rate=10:duration=7",
                "-f", "lavfi", "-i", "testsrc=size=640x360:rate=30:duration=7",
                "-filter_complex", "[0:v][1:v]concat=n=2:v=1[v]",
                "-map", "[v]",
                "-fps_mode", "vfr",
                "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p",
                filePath
            ]);
            return filePath;
        }

        private string CreateVideo(
            string fileName,
            int width,
            int height,
            bool withAudio,
            int durationSeconds = 2,
            int frameRate = 10)
        {
            var filePath = tempDirectory.GetPath(fileName);
            string[] audioInputArgs = withAudio ? ["-f", "lavfi", "-i", $"sine=frequency=440:duration={durationSeconds}"] : [];
            string[] audioOutputArgs = withAudio ? ["-c:a", "aac"] : [];

            RunFFmpeg(
            [
                "-f", "lavfi", "-i", $"testsrc=size={width}x{height}:rate={frameRate}:duration={durationSeconds}",
                .. audioInputArgs,
                "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p",
                .. audioOutputArgs,
                filePath
            ]);
            return filePath;
        }

        private string CreateVideoWithSubtitles()
        {
            var filePath = tempDirectory.GetPath("with-subtitles.mkv");
            var englishSubtitlesPath = tempDirectory.GetPath("en.srt");
            var italianSubtitlesPath = tempDirectory.GetPath("it.srt");
            File.WriteAllText(englishSubtitlesPath, "1\n00:00:00,000 --> 00:00:01,500\nHello world\n");
            File.WriteAllText(italianSubtitlesPath, "1\n00:00:00,000 --> 00:00:01,500\nCiao mondo\n");

            RunFFmpeg(
            [
                "-f", "lavfi", "-i", "testsrc=size=640x360:rate=10:duration=2",
                "-i", englishSubtitlesPath,
                "-i", italianSubtitlesPath,
                "-map", "0:v", "-map", "1:s", "-map", "2:s",
                "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p",
                "-c:s", "srt",
                filePath
            ]);
            return filePath;
        }

        private static void RunFFmpeg(string[] args)
        {
            var result = Process.RunAndCaptureText(
                FFmpegLocator.FFmpegPath ?? throw new InvalidOperationException(FFmpegLocator.UnavailableMessage),
                ["-loglevel", "error", "-nostdin", "-y", .. args]);

            if (result.ExitStatus.ExitCode != 0)
                throw new InvalidOperationException(
                    $"FFmpeg failed with exit code {result.ExitStatus.ExitCode}: {result.StandardError}");
        }
    }
}
