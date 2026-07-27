open System
open System.IO
open System.Reflection
open System.CommandLine
open FSharp.Json

/// <summary>
/// Provides file path utilities for configuration, template, and history files.
/// </summary>
module Files =
    /// <summary>
    /// Gets the root directory of the executing assembly.
    /// </summary>
    /// <returns>Result containing the root directory path or an error message.</returns>
    let root =
        Assembly.GetExecutingAssembly().Location
        |> Path.GetDirectoryName
        |> function
            | null -> Error "Root path not available."
            | s -> Ok s

    /// <summary>
    /// Gets the configuration file path from the user's profile directory.
    /// </summary>
    /// <returns>Result containing the config file path or an error message if not found.</returns>
    let configFile =
        let path =
            Path.Combine(Environment.GetFolderPath Environment.SpecialFolder.UserProfile, "config.json")

        if File.Exists path then
            Ok path
        else
            Error <| sprintf "Configuration file not found in %s" path

    /// <summary>
    /// Gets the template file path from the root directory.
    /// </summary>
    /// <returns>Result containing the template file path or an error message if not found.</returns>
    let templateFile =
        root
        |> Result.bind (fun x ->
            let path = Path.Combine(x, "template.json")

            if File.Exists path then
                Ok path
            else
                Error <| sprintf "Template file not found in %s" path)

    /// <summary>
    /// Gets the history file path from the root directory.
    /// </summary>
    /// <returns>Result containing the history file path or an error message if not found.</returns>
    let historyFile =
        root
        |> Result.bind (fun x ->
            let path = Path.Combine(x, "history.json")

            if File.Exists path then
                Ok path
            else
                Error <| sprintf "History file not found in %s" path)

/// <summary>
/// Defines placeholder strings for template replacement.
/// </summary>
module Placeholders =
    let shell = "{{shell}}"
    let content = "{{content}}"

/// <summary>
/// Reads the configuration file from the user's profile directory.
/// </summary>
/// <returns>Result containing the deserialized <c>Chat.ApiConfig</c> or an error message.</returns>
let readConfig () =
    Files.configFile
    |> Result.map (File.ReadAllText >> Json.deserialize<Chat.ApiConfig>)

/// <summary>
/// Represents a template with shell and message configurations.
/// </summary>
type Template =
    {
        shell: string
        ask: Chat.Message array
        chat: Chat.Message array
    }

/// <summary>
/// Reads the template file from the application directory.
/// </summary>
/// <returns>Result containing the deserialized <c>Template</c> or an error message.</returns>
let readTemplate () =
    Files.templateFile
    |> Result.map (File.ReadAllText >> Json.deserialize<Template>)

/// <summary>
/// Reads the chat history file from the application directory.
/// </summary>
/// <returns>Result containing the deserialized message history array or an empty array if the file is empty.</returns>
let readHistory () =
    Files.historyFile
    |> Result.map (fun s ->
        s
        |> File.ReadAllText
        |> function
            | "" -> [||]
            | s -> Json.deserialize<Chat.Message array> s)

/// <summary>
/// Represents the type of a line in the input data.
/// </summary>
type LineType =
    | Comment
    | Code

/// <summary>
/// Represents the state of line processing.
/// </summary>
type ReadState =
    {
        TempLine: char list
        LineType: LineType
    }

[<Literal>]
let token = "```"

/// <summary>
/// Processes and prints a character sequence with syntax highlighting.
/// </summary>
/// <param name="data">The character sequence to process.</param>
let readAndPrint (data: char seq) =
    let clearLine () =
        Console.CursorLeft <- 0
        Console.Write(String(' ', Console.WindowWidth))
        Console.CursorLeft <- 0

    let printLine (lineType: LineType) (line: string) =
        match lineType with
        | Code ->
            Console.ForegroundColor <-
                if line.TrimStart().StartsWith '#' then
                    ConsoleColor.Green
                else
                    ConsoleColor.White

            printfn "%s" line
        | Comment ->
            Console.ForegroundColor <- ConsoleColor.Green

            match line with
            | "" -> printfn ""
            | l -> printfn "# %s" l

    let processLine (acc: ReadState) (datum: char) =
        if datum = '\n' then
            let line = acc.TempLine |> List.rev |> Array.ofList |> String
            let containsToken = line.TrimStart().StartsWith token

            if containsToken then
                let lineType' =
                    match acc.LineType with
                    | Comment -> Code
                    | Code -> Comment

                { TempLine = []; LineType = lineType' }
            else
                for i = 0 to float acc.TempLine.Length / float Console.WindowWidth |> Math.Floor |> int do
                    if i > 0 then
                        Console.CursorTop <- Console.CursorTop - 1

                    clearLine ()

                printLine acc.LineType line
                { acc with TempLine = [] }
        else
            Console.ForegroundColor <- ConsoleColor.Gray
            printf "%c" datum

            { acc with
                TempLine = datum :: acc.TempLine
            }

    let {
            TempLine = tempLine
            LineType = lineType
        } =
        Seq.fold processLine { TempLine = []; LineType = Comment } data

    for i = 0 to float tempLine.Length / float Console.WindowWidth |> Math.Floor |> int do
        if i > 0 then
            Console.CursorTop <- Console.CursorTop - 1

        clearLine ()

    let line = tempLine |> List.rev |> Array.ofList |> String

    if not <| line.TrimStart().StartsWith token then
        printLine lineType line

    Console.ForegroundColor <- ConsoleColor.White

/// <summary>
/// Replaces placeholders in a chat message with specified shell and content.
/// </summary>
/// <param name="shell">The shell string to replace the shell placeholder.</param>
/// <param name="content">The content string to replace the content placeholder.</param>
/// <param name="message">The chat message containing placeholders.</param>
/// <returns>The chat message with placeholders replaced.</returns>
let replacePlaceholders (shell: string, content: string) (message: Chat.Message) =
    let content' =
        message.content
            .Replace(Placeholders.shell, shell)
            .Replace(Placeholders.content, content)

    { message with content = content' }

/// <summary>
/// Sends a single question to the chatbot and retrieves the response.
/// </summary>
/// <param name="content">The question or message content to send.</param>
/// <returns>Async result containing the chatbot response or an error message.</returns>
let askAsync (content: string) =
    async {
        match readConfig (), readTemplate () with
        | Ok c, Ok t ->
            let messages = t.ask |> Array.map (replacePlaceholders (t.shell, content))
            return! Chat.sendAsync c messages
        | error -> return Error <| sprintf "%A" error
    }

/// <summary>
/// Sends a message to the chatbot, maintaining chat history.
/// </summary>
/// <param name="content">The message content to send.</param>
/// <returns>Async result containing the chatbot response or an error message.</returns>
let chatAsync (content: string) =
    async {
        match readConfig (), readTemplate (), readHistory () with
        | Ok c, Ok t, Ok h ->
            let messages =
                match h with
                | [||] -> t.chat |> Array.map (replacePlaceholders (t.shell, content))
                | h ->
                    let message: Chat.Message =
                        {
                            role = Chat.Role.user
                            content = content
                        }

                    Array.append h [| message |]

            let! response = Chat.sendAsync c messages

            match response, Files.historyFile with
            | Ok _, Ok path ->
                do! File.WriteAllTextAsync(path, Json.serialize messages) |> Async.AwaitTask
                return response
            | error -> return Error <| sprintf "%A" error
        | error -> return Error <| sprintf "%A" error
    }

/// <summary>
/// Clears the chat history file.
/// </summary>
let clear () =
    match Files.historyFile with
    | Ok s ->
        File.WriteAllText(s, "")
        printfn "Chat history has cleared"
    | Error s -> printfn "%s" s

/// <summary>
/// Entry point for the command-line interface.
/// </summary>
/// <param name="argv">Command-line arguments.</param>
/// <returns>Exit code (0 for success).</returns>
[<EntryPoint>]
let main argv =
    let rootCommand = RootCommand "Ask a single question and get an answer"
    let chatCommand = Command("chat", "Start or continue a chat session with history")
    let clearCommand = Command("clear", "Reset the chat session by clearing history")

    let messageArg =
        Argument<string>("message", "The question or message to send to the chatbot")

    rootCommand.AddArgument messageArg
    rootCommand.AddCommand chatCommand
    rootCommand.AddCommand clearCommand
    chatCommand.AddArgument messageArg

    let ask content =
        content
        |> askAsync
        |> Async.RunSynchronously
        |> function
            | Ok data -> readAndPrint data
            | Error s -> printfn "%s" s

    rootCommand.SetHandler(ask, messageArg)

    let chat content =
        content
        |> chatAsync
        |> Async.RunSynchronously
        |> function
            | Ok data ->
                readAndPrint data
                let response = data |> Array.ofSeq |> String

                let message: Chat.Message =
                    {
                        role = Chat.Role.assistant
                        content = response
                    }

                match Files.historyFile, readHistory () with
                | Ok path, Ok history ->
                    let messages' = Array.append history [| message |]

                    File.WriteAllText(
                        path,
                        Json.serialize <| if messages'.Length > 20 then messages'[..19] else messages'
                    )
                | error -> printfn "%A" error
            | Error s -> printfn "%s" s

    chatCommand.SetHandler(chat, messageArg)
    clearCommand.SetHandler clear
    // ask "hello"
    // Console.ReadLine() |> int
    rootCommand.Invoke argv
