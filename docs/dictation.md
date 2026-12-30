# Dictate

Place the caret in your prompt and choose the **microphone**. Read the local processing notice, then choose **Start recording**. Wait for **Recording** before you speak. Choose **Stop recording** to insert the words at the caret. The microphone stops automatically after two minutes.

- In the composer, **Ctrl+Shift+D** (or **⌘+Shift+D** on macOS) opens Dictate. Press it again to start, then once more to stop.
- **Esc** or **Cancel** discards the recording, including during transcription. If you edit the draft while recording, AgentGrid keeps your edits and discards the transcript.
- Check the text before choosing **Start**, **Steer** or **Queue**. Dictate never submits a task. Your existing attachments stay in the prompt.

## Set up local speech recognition

Install these tools **on the computer where you type**, even if your agents run elsewhere. You only need them for Dictate.

1. Install [FFmpeg](https://ffmpeg.org/download.html) and [whisper.cpp](https://github.com/ggml-org/whisper.cpp#quick-start). Use the executable named `whisper-cli`. Put both programs on your search path. Check that `ffmpeg -version` and `whisper-cli -h` work in a new terminal.
2. Download a compatible multilingual [ggml-base.bin](https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-base.bin) model. Create the folder `.agentgrid` inside your home folder and put the file there. The default Windows path is `%USERPROFILE%\.agentgrid\ggml-base.bin`. Linux and macOS use `~/.agentgrid/ggml-base.bin`.
3. For a different [Whisper model](https://github.com/ggml-org/whisper.cpp/tree/master/models), set `AGENTGRID_WHISPER_MODEL` to the full path of its local file. Restart AgentGrid after changing environment variables. If you set them in a terminal, start AgentGrid from that terminal.

| System | Input and permissions |
| --- | --- |
| Windows | Use FFmpeg with DirectShow. AgentGrid chooses the first audio input. If access fails, allow desktop apps to use the microphone in Windows privacy settings. To choose a device, run `ffmpeg -list_devices true -f dshow -i dummy` and set `AGENTGRID_MICROPHONE` to its exact audio name without the quotes. |
| Linux | Use FFmpeg with PulseAudio support. Start a PulseAudio session or the PipeWire PulseAudio service. Check the default source in sound settings. Set `AGENTGRID_MICROPHONE` to a source name from `pactl list short sources` to override it. |
| macOS | Use FFmpeg with AVFoundation. Grant microphone permission to the requesting application under **Privacy & Security → Microphone**. The default input follows system settings. To select another, run `ffmpeg -f avfoundation -list_devices true -i ""` and set `AGENTGRID_MICROPHONE` to the audio index, such as `0`. |

## Quick dictation privacy and recovery

With the composer microphone shortcut, FFmpeg captures audio only after you start recording. AgentGrid passes the samples in memory to the local Whisper process. It does not save an audio file or send audio to the grid. Once you submit the text it follows the same route as a typed prompt.

If setup fails, check that both tools are available to the desktop user and the model file is readable. If the microphone fails, check the input level, close other applications using it exclusively and grant permission before choosing **Try again**. If transcription times out, use a shorter phrase or a smaller model. A failed attempt leaves your draft intact.

## Review audio before adding it

Choose **Audio** in the composer, **Dictate feedback** in a diff review, or **Dictate note** in the preview window. The dialog opens without starting the microphone. **Start recording** uses the device permissions above. Stop within two minutes, or choose **Import WAV** for an existing mono 16 kHz, 16-bit PCM recording up to two minutes long in a WAV file of at most 4 MiB. **Play clip** requires `ffplay` on the search path.

The dialog keeps a temporary WAV for review. Discarding a clip, replacing it or closing the dialog removes its temporary copy. An imported original is left alone. Choose one outcome.

- **Transcribe locally** runs the local Whisper model. Edit the text and optionally choose **Clean up transcript** to trim spaces and blank lines on this device. **Insert transcript** inserts the text at the original caret in the prompt, review feedback or preview note. If you selected text, the transcript follows the selection and keeps the selected words. The character limit includes any spaces added between words. If the draft changes while you review, the editor keeps your changes and discards the insertion. The editor never posts a comment, submits a task or sends an annotation automatically.
- **Remote transcription** uses an OpenAI-compatible multipart transcription endpoint. Enter the complete HTTPS URL, model identifier and optional name of a token environment variable beginning with `AGENTGRID_TRANSCRIPTION_`. Set the token before starting the Master. Never paste its value into the dialog. For a local service, HTTP is allowed with a literal loopback address such as `http://127.0.0.1:8080/v1/audio/transcriptions`. These settings apply only to the open dialog.
- **Attach WAV** in the composer keeps a separate audio copy with the unsent prompt. Remove the attachment to delete that copy. Sending the task can upload it to participating nodes, even if you transcribed locally. Provider support for listening to attached files varies.

**Review remote upload** shows the destination and recording details. **Send audio for transcription** sends the entire recording, including background sounds, and the model name. Check the provider's retention and pricing first. A provider must return a JSON object with a text field within three minutes and 64 KiB. Changing the destination or recording invalidates the review. Cancel stops pending processing but cannot recall a transmitted recording.
