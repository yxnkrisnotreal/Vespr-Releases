<div align="center">

<img src="docs/vespr-banner.gif" alt="Vespr, your local AI assistant. Mint arcs orbit the Vespr icon." width="880">

# Vespr

**An on-device AI assistant for Windows and iPhone.**

Plan your day, capture a note, or start a conversation. Pair your devices to pick up where you left off.

[Windows installer](https://github.com/yxnkrisnotreal/Vespr-Releases/releases/latest/download/Vespr-Setup.exe) · [Portable Windows app](https://github.com/yxnkrisnotreal/Vespr-Releases/releases/latest/download/Vespr.exe) · [iPhone build guide](ios/README.md) · [Static banner](docs/vespr-banner.png)

</div>

## Screenshots

<table>
  <tr>
    <th>Windows · Assistant</th>
    <th>iPhone · Dashboard</th>
  </tr>
  <tr>
    <td valign="top"><img src="docs/vespr-windows.jpg" alt="Vespr on Windows with the integrated title bar, assistant dashboard, and workspace sidebar" width="620"></td>
    <td valign="top"><img src="docs/vespr-iphone.png" alt="Vespr on iPhone with dashboard shortcuts and tabs for tasks, notes, and reminders" width="220"></td>
  </tr>
</table>

<details>
  <summary>Windows · Summaries</summary>
  <br>
  <img src="docs/vespr-windows-summaries.jpg" alt="Vespr on Windows with the integrated title bar and document summarization panel" width="820">
</details>

## What you can do

| | Windows | iPhone |
| --- | --- | --- |
| **Chat and organize** | On-device chat, tasks, notes, and reminders | On-device chat, tasks, notes, and reminders |
| **Use your voice** | “Hey Vespr” hands-free mode, dictation, and Chatterbox Turbo voice previews | Dictation and spoken replies |
| **Summarize** | Word, text, Markdown, CSV, logs, and pasted text | Imported text and screenshots |
| **Use device features** | Select and test your microphone and speakers | Local weather, Shortcuts, and an optional Proton Mail relay |
| **Continue on another device** | Paired Wi-Fi sync | Paired Wi-Fi sync |

Try **“Plan my day”**, **“Note: Parking space B12”**, or **“Remind me in 20 minutes to stretch.”** Built-in organizer commands are available before you download the chat model.

## Get started

**Windows** · Use the installer or run the portable executable on 64-bit Windows 10 or 11 with .NET Framework 4.8. Open **Local AI** to pick the Qwen2.5 1.5B CPU model or the optional Qwen3 4B Instruct Vulkan model, then choose **Download local AI**. The GPU profile downloads a 2.50 GB model and uses the first Vulkan device. Under **Voice**, select your audio devices, test them, or enable **Listen for “Hey Vespr”**. Say the wake phrase, wait for the tone, then ask your question.

**iPhone** · Vespr targets iOS 17 or later. Build and sign it with Xcode using the [iPhone build guide](ios/README.md). On your iPhone, open **Local AI** to download the model for chat. The simulator can run the organizer and parser. Model inference needs an iPhone.

## Update on Windows

Vespr checks the public Windows releases on startup. A newer version downloads automatically, is verified against the GitHub SHA-256 digest and version, and installs when you close the app. View the status or retry under **Local AI → Updates**. Installed and portable copies in writable folders support updates without a GitHub account or API key.

## Pair your PC and iPhone

1. Connect both devices to the same Wi-Fi network.
2. On Windows, choose **Local AI → Workspace sync → Pair iPhone over Wi-Fi**.
3. On iPhone, open **Local AI → Wi-Fi sync**, enter the full pairing code, and tap **Pair with PC**. Allow Local Network access if prompted.
4. Keep Vespr running on the PC and open on the iPhone. The iPhone checks for changes about every 10 seconds and shows the last successful sync time.

Sync shares tasks, notes, reminders, and the latest 100 completed chat exchanges with the paired device. Model files, account credentials, and imported source files stay on their respective devices. [Proton Mail relay setup](ios/MailRelay/README.md)

## Build from source

| Platform | Entry point |
| --- | --- |
| Windows | Run `./Build.ps1` in PowerShell to produce `build/Vespr.exe`. The C# and XAML sources are in [src](src/). |
| iPhone | Open [ios/Yxrvis.xcodeproj](ios/Yxrvis.xcodeproj) in Xcode and select the **Yxrvis** scheme. The release preparation script is in [ios/Scripts](ios/Scripts/). |

Vespr uses Qwen2.5-1.5B Instruct for chat and llama.cpp for on-device inference. Windows can download Chatterbox Turbo for spoken replies. [Qwen weights](https://huggingface.co/Qwen/Qwen2.5-1.5B-Instruct-GGUF) · [llama.cpp](https://github.com/ggml-org/llama.cpp/releases/tag/b11887) · [Chatterbox Turbo](https://huggingface.co/ResembleAI/chatterbox-turbo-ONNX)
