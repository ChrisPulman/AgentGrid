# Dictate

Press **Ctrl+Shift+D** once anywhere in an AgentGrid Master window to start recording. On macOS you can also use **⌘+Shift+D**. The shortcut works while you review a file, use a project terminal or have a dialog open. The Master adds the transcript to the current prompt at its saved caret position. You can keep looking at the screen you are describing.

- The indicator shows **Checking local dictation** while Whisper and the microphone start. Press **Esc** to cancel during this check. Wait for **Recording** at the top right before speaking. Drag the label to move it out of the way. Press the shortcut again or choose **Stop** on the indicator to finish. The indicator closes and Whisper transcribes locally. Recording stops automatically after two minutes.
- You can also click the prompt microphone once to start and again to stop. Press **Esc** in AgentGrid or use the discard button to cancel, including during transcription.
- Before capture, the Master checks that the model file exists and `whisper-cli -h` succeeds. If either check fails, follow the setup instructions and try the shortcut again. The microphone stays off while setup is incomplete. Press **F1** while the setup notice is visible to focus its help link. Press **Enter** to open the guide or **Esc** to dismiss the notice.
- Switching projects, tasks or workers cancels dictation. If you edit the draft while recording, AgentGrid keeps your edits and discards the transcript.
- Check the text before choosing **Start**, **Steer** or **Queue**. Dictate never submits a task. Your existing attachments stay in the prompt.

## Set up local speech recognition

Set up speech recognition **on the computer where you type**, even if your agents run elsewhere. AgentGrid bundles native SDL3 for audio capture and playback and HyperCodecs for audio processing; you do not need to install FFmpeg or ffplay.

1. Install [whisper.cpp](https://github.com/ggml-org/whisper.cpp#quick-start). Use the executable named `whisper-cli`, put it on your search path, and check that `whisper-cli -h` works in a new terminal.
2. Download a compatible multilingual [ggml-base.bin](https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-base.bin) model. Create the folder `.agentgrid` inside your home folder and put the file there. The default Windows path is `%USERPROFILE%\.agentgrid\ggml-base.bin`. Linux and macOS use `~/.agentgrid/ggml-base.bin`.
3. For a different [Whisper model](https://github.com/ggml-org/whisper.cpp/tree/master/models), set `AGENTGRID_WHISPER_MODEL` to the full path of its local file. Restart AgentGrid after changing environment variables. If you set them in a terminal, start AgentGrid from that terminal.

Leave `AGENTGRID_MICROPHONE` unset to use the system default input. On any supported system, set it to an exact SDL input name or a zero-based input index to override the default. Restart AgentGrid after changing it. You can also choose an input in the Audio review dialog; that choice applies to all recording on this Master until it restarts.

| System | Input and permissions |
| --- | --- |
| Windows | If access fails, allow microphone access and allow desktop apps to use the microphone in Windows privacy settings. Check the selected input in sound settings. |
| Linux | Check that the local audio service is running and the intended input is available and selected in sound settings. Check any permissions or sandbox restrictions that apply to the application. |
| macOS | Grant microphone permission to the requesting application under **Privacy & Security → Microphone**. Check the selected input in sound settings. |

## Quick dictation privacy and recovery

With the composer microphone shortcut, AgentGrid captures audio only after you start recording. AgentGrid passes the samples in memory to the local Whisper process. It does not save an audio file or send audio to the grid. Once you submit the text it follows the same route as a typed prompt.

If setup fails, check that `whisper-cli` is available to the desktop user and the model file is readable. If the microphone fails, check the input level, close other applications using it exclusively and grant permission before choosing **Try again**. If transcription times out, use a shorter phrase or a smaller model. A failed attempt leaves your draft intact.

## Review audio before adding it

Choose **Audio** in the composer, **Dictate feedback** in a diff review, or **Dictate note** in the preview window. The dialog opens without starting the microphone. Select an input if needed, then choose **Start recording** using the device permissions above. Stop within two minutes, or choose **Import WAV** for an existing mono 16 kHz, 16-bit PCM recording up to two minutes long in a WAV file of at most 4 MiB. Choose **Play clip** to listen; while playing, the control changes to **Stop playback**. Stopping playback keeps the clip and transcript for review.

The dialog keeps a temporary WAV for review. Discarding a clip, replacing it or closing the dialog removes its temporary copy. An imported original is left alone. **Discard clip** removes the audio and its upload approval while keeping your editable transcript. Recording or importing a replacement also keeps your text. Each transcription adds a new paragraph. Clear the text first if you want to replace it. Choose one outcome.

- **Transcribe locally** runs the local Whisper model. Edit the text and optionally choose **Clean up transcript** to trim spaces and blank lines on this device. **Insert transcript** inserts the text at the original caret in the prompt, review feedback or preview note. If you selected text, the transcript follows the selection and keeps the selected words. The character limit includes any spaces added between words. If the draft changes while you review, the editor keeps your changes and discards the insertion. The editor never posts a comment, submits a task or sends an annotation automatically.
- **Remote transcription** uses an OpenAI-compatible multipart transcription endpoint. Enter the complete HTTPS URL, model identifier and optional name of a token environment variable beginning with `AGENTGRID_TRANSCRIPTION_`. Set the token before starting the Master. Never paste its value into the dialog. For a local service, HTTP is allowed with a literal loopback address such as `http://127.0.0.1:8080/v1/audio/transcriptions`. These settings apply only to the open dialog.
- **Attach WAV** in the composer keeps a separate audio copy with the unsent prompt. Remove the attachment to delete that copy. Sending the task can upload it to participating nodes, even if you transcribed locally. Provider support for listening to attached files varies.

**Review remote upload** shows the destination and recording details. **Send audio for transcription** sends the entire recording, including background sounds, and the model name. Check the provider's retention and pricing first. A provider must return a JSON object with a text field within three minutes and 64 KiB. Changing the destination or recording invalidates the review. Cancel stops pending processing but cannot recall a transmitted recording.
