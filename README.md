# shhelp

A minimal F# .NET 9 CLI chatbot that streams responses from any OpenAI-compatible chat completions API.

## Setup

Create `config.json` in your user profile directory (`~`):

```json
{
  "ApiKey": "sk-...",
  "HostUrl": "https://api.openai.com",
  "Model": "gpt-4o"
}
```

Supports any OpenAI-compatible provider — just change `HostUrl` and `Model`.

## Usage

```bash
dotnet run -- <question>               # single Q&A
dotnet run -- chat <message>           # multi-turn chat with history
dotnet run -- clear                    # reset chat history
```

## Build

```bash
dotnet build
```

Requires [.NET 9 SDK](https://dotnet.microsoft.com/download).

## How it works

- `template.json` defines system/user message templates with `{{shell}}` and `{{content}}` placeholders
- The API streams back via SSE — responses render token-by-token in the terminal
- Code blocks and comments get syntax-colored output
- Chat history persists to `history.json` alongside the executable (capped at 20 messages)
