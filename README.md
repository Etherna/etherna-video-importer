# Etherna Video Importer

## Overview
Tool to import videos on Etherna from different sources.

## Instructions
Download the package of your system from the [release page](https://github.com/Etherna/etherna-video-importer/releases), and extract it: it holds the `evi` executable alone, a native executable which runs with nothing else installed but FFmpeg and FFprobe 9 or newer, with the SVT-AV1 and x264 encoders.

The videos of the Devcon Archive, imported before by `evid`, are imported by `devcon-import.sh` in this repository,
a script over `evi import json`.

### Setup FFmpeg and FFprobe
To run the importer you need to download [FFmpeg and FFprobe](https://ffmpeg.org/download.html) 9 or newer locally, built with the SVT-AV1 (`libsvtav1`) and x264 (`libx264`) encoders, and copy them into a folder named `FFmpeg` beside the executable, install them globally, or specify their folder with `--ffmpeg-path`. On Windows take a "full" build, as the one of [gyan.dev](https://www.gyan.dev/ffmpeg/builds/) (`choco install ffmpeg-full`): the "essentials" one, which `choco install ffmpeg` installs, has no SVT-AV1.

A video is encoded in HLS: AV1 variants at each height from 360p up to its own, an H.264 variant at the highest of those heights up to 480p for the players that can't decode AV1, and its audio once, in AAC, as a stream that the variants share and that plays alone.

### How to use
`evi import` imports the videos of a source, with a command for each kind of source:

```
evi import youtube https://www.youtube.com/@my-channel --ttl 180
evi import file path/to/video.mp4 --title "My video" --description "What my video is about"
evi import directory path/to/videos --remove-missing
evi import json path/to/list.json --dry
```

An option goes anywhere after the command it is of: the ones of `evi` (the access to Etherna, the dry mode) also before
`import`, the ones of `import` before or after the source, and among or after its args too.

**A video file.** `evi import file` takes the path of a file, its url, or its address on Swarm
(`bzz://REFERENCE[/PATH]`), which is read from the gateway the program works with. The title and the description that
`--title` and `--description` don't give are asked on the terminal. The thumbnail is a frame of the video, unless
`--thumbnail` gives one.

**An HLS video on Swarm** is imported from its playlist, as `bzz://REFERENCE/sources/hls/master.m3u8` for the ones that
Etherna publishes. When it already is what `evi` would publish, it is published by reference: its streams stay where
they are, and only a new video manifest, with the thumbnails, is uploaded. Those streams last as long as the postage
batch of who uploaded them, unless something keeps them: `--pin` pins them with the new manifest, and the log warns when
it is not given. It needs:

* a master playlist, with the files of the video in its directory, and playlists that are ended, not encrypted, and
  with a file for each segment, but for the i-frame playlists, which list parts of the segments;
* streams in H.264 or AV1, not interlaced, with 8 bit 4:2:0 pixels, and the audio in AAC;
* an H.264 stream up to 480p, the one that every player can play, and the codecs of the streams declared in the master
  playlist when some are in AV1;
* no video rendition beside its streams.

What its master playlist lists more is published with it: the audio of other languages, the streams with the audio
alone, the subtitles and the i-frame playlists.

Any other one is downloaded, its best stream with its audio, and encoded as any other video. The log says what it misses,
and warns when the video has other renditions, as the audio of another language or the subtitles: the encoding leaves
them out. A video is refused when it is encrypted, or when its master playlist doesn't tell whether a stream has a
video: the stream declares neither its resolution, nor audio codecs alone, nor the playlist of an audio rendition.

**A directory.** `evi import directory` imports every video file that a local directory holds (3gp, avi, flv, m2ts, m4v,
mkv, mov, mp4, mpeg, mpg, mts, ogv, webm, wmv), without the hidden ones and the ones in its sub directories. A new video
takes the name of its file as title, with no description, while a video already published keeps its own: give them with
`evi import file` on the same file. With `--remove-missing` the published videos of the directory whose file is no more
there are removed from the index, and not the ones of another directory. A directory without video files is refused, as
the one of a disk that is not mounted.

A local file is known by its absolute path: a run on it, alone or with its directory, finds the video it published,
while the same file in another place is a new video. A file changed in its place is uploaded again with `--force`.

**EthernaVideoImporter's help**
```
evi
Tool to import videos on Etherna from different sources

Usage:  evi [OPTIONS] COMMAND

Commands:
  import    Import videos on Etherna from a source

Options:
  -k, --api-key string        Api Key (optional)
  -i, --ignore-update         Ignore new version of EthernaVideoImporter
      --dry                   Run in dry mode. Any action on swarm gateway or index is performed read-only
      --bee-node              Use bee node as gateway
      --gateway-url string    Connect gateway with custom URL

Program distributed under AGPLv3 license. Copyright since 2022 by Etherna SA.
You can find source code at: https://github.com/Etherna/etherna-video-importer

Run 'evi -h' or 'evi --help' to print help.
Run 'evi COMMAND -h' or 'evi COMMAND --help' for more information on a command.
```

**Help of the import command**
```
evi import
Import videos on Etherna from a source

Usage:  evi import [OPTIONS] COMMAND

Commands:
  directory    Import every video file of a local directory, each with the name of its file as title
  file         Import a video file, local, online or on Swarm, asking for its title and description when not given
  json         Import from json video list (see 'evi import json --help' for its format)
  youtube      Import from multiple YouTube links. Supports videos, channels and playlists urls

Options:
  -f, --ffmpeg-path string                          Path to FFmpeg folder (default: search to <app_dir>/FFmpeg or global install)
  -a, --auto-purchase                               Accept automatically the purchase and the dilution of all batches
  -w, --write-file string                           Write the result of each video as a JSON line to a file, or to the standard output with '-'
      --working-dir string                          Use custom working directory (default: etherna-video in the cache directory of the user)
      --yt-autogen-sub                              Import also YouTube autogenerated subtitles
      --yt-cookies string                           List of cookies to use with YouTube requests, divided by ';'
      --yt-cookies-file string                      File path with list of cookies to use with YouTube requests, divided by ';'
  -t, --ttl int32                                   TTL (days) Postage Stamp (default: 365 days)
  -c, --compact-level uint16                        Compaction level of the chunks, which lowers the depth of the postage batch: 0 for none (default: 65535)
  -o, --offer                                       Offer video downloads to everyone
      --pin                                         Pin videos
      --force                                       Force upload video if they already have been uploaded
  -m, --remove-missing                              Remove indexed videos generated with this tool but missing from source
      --remove-unrecognized                         Remove indexed videos not generated with this tool
  -u, --unpin                                       Try to unpin contents removed from index
      --bitrate-reduction ffmpegbitratereduction    Reduce bitrate from HLS standard. Default: Normal
                                                    ffmpegbitratereduction: none, low, normal, high, extreme, insane
      --ffmpeg-preset ffmpegh264preset              Preset of the H.264 fallback stream (https://trac.ffmpeg.org/wiki/Encode/H.264#Preset). Default: Medium
                                                    ffmpegh264preset: ultrafast, superfast, veryfast, faster, fast, medium, slow, slower, veryslow, placebo

Options of evi:
  -k, --api-key string        Api Key (optional)
  -i, --ignore-update         Ignore new version of EthernaVideoImporter
      --dry                   Run in dry mode. Any action on swarm gateway or index is performed read-only
      --bee-node              Use bee node as gateway
      --gateway-url string    Connect gateway with custom URL

Option requirements:
  --yt-cookies, --yt-cookies-file are mutual exclusive.
  --ttl has min value 2.

Run 'evi import -h' or 'evi import --help' to print help.
```

**Help of the import of a json list, with the format of the list**
```
evi import json
Import from json video list (see 'evi import json --help' for its format)

Usage:  evi import json [OPTIONS] LIST_URI

Arguments:
  LIST_URI string    Path or url of the json list of the videos to import

Json list format:
  The list is a JSON file with the following structure:

  [
      {
          "Id": "myId1",
          "Title": "First video title",
          "Description": "My first video description",
          "Source": "path/to/your/video1.mp4",
          "ThumbnailFilePath": "path/to/your/optional/thumbnail1.jpg",
          "OldIds": [
              "optionalOldId1",
              "optionalOldId2"
          ]
      },
      {
          "Id": "myId2",
          "Title": "Second video title",
          "Description": "My second video description",
          "Source": "http://example.com/stream.m3u8",
          "ThumbnailFilePath": "path/to/your/optional/thumbnail2.jpg"
      },
      {
          "Id": "myId3",
          "Title": "Optional title, in place of the YouTube one",
          "Description": "Optional description, in place of the YouTube one",
          "Source": "https://www.youtube.com/watch?v=xxxxxxxxxxx",
          "ThumbnailFilePath": "path/to/your/optional/thumbnail3.jpg"
      },
      ...
  ]

  Id field is mandatory, and is needed to trace same video through different executions. Each Id needs to be unique.
  Source field is mandatory too. It is the path, the url or the Swarm address (bzz://REFERENCE[/PATH]) of a video file, or the url of a YouTube video.
  Title and Description are mandatory with a video file.
  A YouTube video is imported with its subtitles. It keeps its YouTube title, description and thumbnail where the list doesn't give them.

Options of evi import:
  -f, --ffmpeg-path string                          Path to FFmpeg folder (default: search to <app_dir>/FFmpeg or global install)
  -a, --auto-purchase                               Accept automatically the purchase and the dilution of all batches
  -w, --write-file string                           Write the result of each video as a JSON line to a file, or to the standard output with '-'
      --working-dir string                          Use custom working directory (default: etherna-video in the cache directory of the user)
      --yt-autogen-sub                              Import also YouTube autogenerated subtitles
      --yt-cookies string                           List of cookies to use with YouTube requests, divided by ';'
      --yt-cookies-file string                      File path with list of cookies to use with YouTube requests, divided by ';'
  -t, --ttl int32                                   TTL (days) Postage Stamp (default: 365 days)
  -c, --compact-level uint16                        Compaction level of the chunks, which lowers the depth of the postage batch: 0 for none (default: 65535)
  -o, --offer                                       Offer video downloads to everyone
      --pin                                         Pin videos
      --force                                       Force upload video if they already have been uploaded
  -m, --remove-missing                              Remove indexed videos generated with this tool but missing from source
      --remove-unrecognized                         Remove indexed videos not generated with this tool
  -u, --unpin                                       Try to unpin contents removed from index
      --bitrate-reduction ffmpegbitratereduction    Reduce bitrate from HLS standard. Default: Normal
                                                    ffmpegbitratereduction: none, low, normal, high, extreme, insane
      --ffmpeg-preset ffmpegh264preset              Preset of the H.264 fallback stream (https://trac.ffmpeg.org/wiki/Encode/H.264#Preset). Default: Medium
                                                    ffmpegh264preset: ultrafast, superfast, veryfast, faster, fast, medium, slow, slower, veryslow, placebo

Options of evi:
  -k, --api-key string        Api Key (optional)
  -i, --ignore-update         Ignore new version of EthernaVideoImporter
      --dry                   Run in dry mode. Any action on swarm gateway or index is performed read-only
      --bee-node              Use bee node as gateway
      --gateway-url string    Connect gateway with custom URL

Option requirements:
  --yt-cookies, --yt-cookies-file are mutual exclusive.
  --ttl has min value 2.

Run 'evi import json -h' or 'evi import json --help' to print help.
```

### Data compaction
A video is uploaded with a postage batch, which holds its chunks in 65536 buckets and must be as deep as its fullest
bucket needs: each level of depth doubles its price. `evi` compacts the chunks of a video: it places each one in the
bucket that holds the fewest, so the buckets fill evenly, and the batch is the smallest that holds the video. The files
of a video of 400 MB fit a batch of depth 17 in place of one of depth 20, an eighth of its price.

A chunk is placed by encrypting it with a key, chosen among the ones that its content gives, up to the level of
`--compact-level` for each chunk: the default is the highest one, since a chunk stops at the first key that takes it
to a bucket among the emptiest, and `0` uploads the chunks as they are. The reference of a compacted file holds its
key, so it is twice as long, while the reference of the video, the one of its manifest, is as long as ever.

A video whose title or description changes gets a new manifest in the postage batch it has, in the buckets that still
have place. When the batch has no place for it, `evi` dilutes the batch to the depth that the manifest needs: a
dilution costs no BZZ, and each level it adds doubles the chunks that the batch holds and halves the time that it
lasts, with every file of the video. So `evi` asks to confirm it first, with the days that the batch lasts before and
after, unless `--auto-purchase` accepts it. A dilution that is denied, or that the gateway refuses, fails the update
with nothing uploaded, and `--force` imports the video again, with a batch of its own.

### Working directory
`evi` imports more videos at once, each at a different step: while a video is encoded, the next one is downloaded,
and the one before is uploaded. Each step works on one video at a time, and a video that completed a step waits for
the next one to be free, so at most 5 videos have files on disk: one for each step from the download to the upload,
and one with its chunks waiting for the upload.

`evi` works on each video in a directory of its own, in `etherna-video` in the cache directory of the user
(`$XDG_CACHE_HOME`, or `~/.cache`, on Linux, `~/Library/Caches` on macOS, `%LOCALAPPDATA%` on Windows), or in the
directory given with `--working-dir`. The directory of a video is deleted when the video is imported. When the
import of a video fails, or the run stops, its directory is kept, and the next run goes on from the last step that was
completed (the download from YouTube or from Swarm, the encoding, the chunks to upload), when the video and the encoding options are
the same, and for the chunks the compaction level too. The files of a step are deleted when the next ones don't need them, so a video whose encoding options change
can have to be downloaded again. A YouTube video starts from the beginning when YouTube gives it in a better quality
than the one downloaded, and a video read from an url always does. The postage batch bought for an upload that didn't
complete is used again for the same chunks, when it still lasts at least half of the `--ttl` asked. A run deletes, when
it starts, the directories of the videos that no run worked on for 7 days.

Two runs can share the working directory, but not a video: a run fails a video that another run is importing.

### Log, results and exit codes
`evi` writes its log on the standard error, and leaves the standard output to the data: the help,
and the results of `evi import -w -`. The lines of the videos in progress are mixed as they are written, each one starting
with its step and the number of its video, like `[encode #4]`. On a terminal, an area under the log keeps the progress
of each step and the question confirming the purchase of a postage batch in view. The log of a run is kept in a file
with `2>`:

```
evi import youtube https://www.youtube.com/@my-channel 2> import.log
```

With `-w`/`--write-file`, `evi` writes the result of each video as soon as it completes, in the order the videos
complete, as a line of JSON
([JSON Lines](https://jsonlines.org)): in a file, created or emptied when the import starts, so a run ending early
leaves the results of what it did, or on the standard output with `-`, for a script to read while the log stays
on the terminal:

```
evi import -w results.jsonl youtube https://www.youtube.com/@my-channel
evi import -w - --api-key <key> youtube https://www.youtube.com/@my-channel | jq -c 'select(.Outcome == "failed")'
```

Every line has the same keys, in the same order, null when they don't apply:

```
{"Outcome":"imported","Removal":null,"CompletedDateTimeUtc":"2026-12-04T14:02:11.5123456Z","SourceMetadata":{"ChannelName":"My channel","PlaylistName":null,"SourceId":"dQw4w9WgXcQ","Duration":"00:03:32","Title":"My title"},"IndexId":"675f…","SwarmReference":"a3f1…","NormalIndexLink":"https://etherna.io/watch/675f…","EmbeddedIndexLink":"https://etherna.io/embed/675f…","NormalPermalink":"https://etherna.io/watch/a3f1…","EmbeddedPermalink":"https://etherna.io/embed/a3f1…","Error":null}
{"Outcome":"removed","Removal":"missing","CompletedDateTimeUtc":"2026-12-04T14:09:47.0214587Z","SourceMetadata":null,"IndexId":"6712…","SwarmReference":"9bc0…","NormalIndexLink":"https://etherna.io/watch/6712…","EmbeddedIndexLink":"https://etherna.io/embed/6712…","NormalPermalink":"https://etherna.io/watch/9bc0…","EmbeddedPermalink":"https://etherna.io/embed/9bc0…","Error":null}
```

* `Outcome` is `imported` for a video uploaded in full (also again, with `--force` or a changed video),
  `updated` for a video with only its manifest uploaded again (its metadata changed), `skipped` for a video
  already on Etherna and unchanged, `removed` for a video removed from the index, and `failed`, with the message
  of the error in `Error`.
* `Removal` is `missing` for a video removed with `--remove-missing`, `unrecognized` with
  `--remove-unrecognized`, and null on the result of an import. A dry run reports the videos it would remove.
* `SourceMetadata` is the source of an imported video (`ChannelName` and `PlaylistName` for YouTube), with
  `Duration` and `Title` null when the run didn't read them: a skipped video has no `Duration`, and a video
  failing before its metadata are read has neither. It is null for a removal.
* `IndexId`, `SwarmReference` and the links are the video on Etherna, also for a skipped video. For a removed
  video, `SwarmReference` is its last valid manifest.

The exit code tells a script whether it can rely on the results:

| Exit code | The run                                                                                                                                                              |
|-----------|----------------------------------------------------------------------------------------------------------------------------------------------------------------------|
| 0         | completed, and every video and removal succeeded                                                                                                                     |
| 1         | completed, and some videos or removals failed: the results say which, with `"Outcome":"failed"`                                                                      |
| 2         | did not complete, or its results are incomplete: the args are not valid, an error stopped it (the sign-in, the end of the session), it found a new version without `--ignore-update`, or a result could not be written |
| 130       | was canceled with Ctrl+C: the videos in progress stop, and their work is kept for the next run                                                                       |
| 143       | was canceled with `SIGTERM`, as with Ctrl+C                                                                                                                          |

## Issue reports
If you've discovered a bug, or have an idea for a new feature, please report it to our issue manager based on Jira https://etherna.atlassian.net/projects/EVI.

Detailed reports with stack traces, actual and expected behaviours are welcome.

## Questions? Problems?
For questions or problems please write an email to [info@etherna.io](mailto:info@etherna.io).

## License

![AGPL Logo](https://www.gnu.org/graphics/agplv3-with-text-162x68.png)

We use the GNU Affero General Public License v3 (AGPL-3.0) for this project.
If you require a custom license, you can contact us at [license@etherna.io](mailto:license@etherna.io).
