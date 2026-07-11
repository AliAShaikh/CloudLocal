# CloudLocal

CloudLocal is a cross-platform application that turns your device into a local cloud server, allowing you to seamlessly share, upload, and download files across devices on the same local network. 

Built with [Avalonia UI](https://avaloniaui.net/) and .NET, CloudLocal provides both a rich desktop interface and a modern web interface for clients connecting to it.

## Features

- **Cross-Platform**: Built with Avalonia UI, targeting Desktop (Windows, macOS, Linux), Android, iOS, and Browser.
- **Local File Server**: Hosts a local web server allowing other devices (like smartphones or tablets) to access your files over the local network without the need for external internet or cloud services.
- **Modern Web Interface**: A sleek, responsive web UI with drag-and-drop file upload, real-time progress tracking, dark/light mode toggle, and live change detection using toaster notifications.
- **My Files Browser**: A native desktop UI for browsing your shared directories and files with drag-and-drop support and a modern vector icon layout.
- **RESTful API**: Includes Swagger documentation for easily testing and interacting with the backend API (`/api/upload`, file management, etc.).
- **High Performance**: Built to handle large file uploads with multipart data processing efficiently.

## Getting Started

### Prerequisites

- [.NET SDK](https://dotnet.microsoft.com/download) (latest version recommended)

### Running the Project

1. Clone the repository:
   ```bash
   git clone https://github.com/AliAShaikh/CloudLocal.git
   cd CloudLocal
   ```

2. Run the desktop application:
   ```bash
   cd CloudLocal.Desktop
   dotnet run
   ```

3. Once running, the application will provide a local IP address and port. Open this URL on any device connected to the same network to access the web interface.

## Project Structure

- `CloudLocal/` - The core Avalonia UI application, ViewModels, and main logic.
- `CloudLocal.Core/` - Core logic, Web API server, models, and services (including the web frontend assets in `Web/`).
- `CloudLocal.Desktop/` - Desktop-specific execution project.
- `CloudLocal.Browser/` - WebAssembly specific execution project.
- `CloudLocal.Android/` - Android specific execution project.
- `CloudLocal.iOS/` - iOS specific execution project.

## License

This project is licensed under the [MIT License](LICENSE) - see the LICENSE file for details.
