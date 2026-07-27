module Chat

open System
open System.IO
open System.Net.Http
open System.Text
open FSharp.Json

/// <summary>
/// Configuration for API authentication and model selection.
/// </summary>
type ApiConfig =
    {
        ApiKey: string
        HostUrl: string
        Model: string
    }

/// <summary>
/// Represents a chat message with a role and content.
/// </summary>
type Message = { role: string; content: string }

/// <summary>
/// Defines role constants for chat messages.
/// </summary>
module Role =
    [<Literal>]
    let user = "user"

    [<Literal>]
    let assistant = "assistant"

    [<Literal>]
    let system = "system"

/// <summary>
/// Extracts content from a streamed API chunk.
/// </summary>
/// <param name="chunk">The raw chunk string from the API stream.</param>
/// <returns>An array of content strings extracted from the chunk.</returns>
let contentOfChunk (chunk: string) =
    let text =
        match chunk with
        | c when c.StartsWith "data: " ->
            match c[6..] with
            | "[DONE]" -> None
            | _ -> Some c[6..]
        | _ -> None

    let chunkObj =
        Option.map
            Json.deserialize<
                {|
                    choices:
                        {|
                            delta: {| content: string option |}
                        |} array
                |}
             >
            text

    match chunkObj with
    | Some o ->
        o.choices
        |> Array.map (fun c ->
            match c.delta.content with
            | Some d -> d
            | None -> "")
    | None -> [||]

/// <summary>
/// Sends messages to the chat API and retrieves a streamed response.
/// </summary>
/// <param name="config">The API configuration containing the key, URL, and model.</param>
/// <param name="messages">The array of messages to send.</param>
/// <returns>Async result containing a sequence of response content strings or an error message.</returns>
let sendAsync (config: ApiConfig) (messages: Message array) =
    async {
        use client = new HttpClient(BaseAddress = Uri config.HostUrl)
        client.DefaultRequestHeaders.Authorization <- Headers.AuthenticationHeaderValue("Bearer", config.ApiKey)
        let url = "v1/chat/completions"

        let requestBody =
            {|
                model = config.Model
                messages = messages
                stream = true
            |}
            |> Json.serialize

        use content = new StringContent(requestBody, Encoding.UTF8, "application/json")
        use request = new HttpRequestMessage(HttpMethod.Post, url)
        request.Content <- content

        try
            let! response =
                Async.AwaitTask
                <| client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead)

            let! responseContent = Async.AwaitTask <| response.Content.ReadAsStreamAsync()
            let reader = new StreamReader(responseContent)

            return
                seq {
                    while not reader.EndOfStream do
                        match reader.ReadLine() |> Option.ofObj with
                        | Some chunk -> chunk
                        | None -> reader.Dispose()
                }
                |> Seq.collect contentOfChunk
                |> Seq.concat
                |> Seq.cache
                |> Ok
        with :? AggregateException as ex ->
            match ex.InnerException with
            | :? HttpRequestException as innerEx -> return Error innerEx.Message
            | _ ->
                raise ex
                return Error ex.Message
    }
