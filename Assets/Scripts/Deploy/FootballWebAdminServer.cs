using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using UnityEngine;

public class FootballWebAdminServer : MonoBehaviour
{
    [Header("Web Server")]
    public int port = 8086;
    public bool startOnAwake = false;

    [Header("Reference")]
    public FootballServerBootstrap bootstrap;

    private readonly ConcurrentQueue<Action> mainThreadActions =
        new ConcurrentQueue<Action>();

    private HttpListener listener;
    private Thread serverThread;
    private bool isRunning;

    private void Start()
    {
        if (bootstrap == null)
            bootstrap = FindFirstObjectByType<FootballServerBootstrap>();

        if (startOnAwake)
            StartWebServer();
    }

    private void Update()
    {
        while (mainThreadActions.TryDequeue(out Action action))
            action?.Invoke();
    }

    public void StartWebServer()
    {
        if (isRunning)
            return;

        if (bootstrap == null)
            bootstrap = FindFirstObjectByType<FootballServerBootstrap>();

        try
        {
            listener = new HttpListener();
            listener.Prefixes.Add($"http://+:{port}/");
            listener.Start();

            isRunning = true;

            serverThread = new Thread(ListenForRequests)
            {
                IsBackground = true,
                Name = "FootballWebAdmin"
            };

            serverThread.Start();

            Debug.Log(
                $"[FOOTBALL WEB] WebUI listening on TCP port {port}."
            );
        }
        catch (Exception exception)
        {
            Debug.LogError(
                $"[FOOTBALL WEB] Cannot start WebUI on port {port}: " +
                $"{exception.Message}"
            );
        }
    }

    private void ListenForRequests()
    {
        while (isRunning && listener != null && listener.IsListening)
        {
            try
            {
                HttpListenerContext context = listener.GetContext();
                ProcessRequest(context);
            }
            catch (HttpListenerException)
            {
                // Expected when the listener is intentionally stopped.
            }
            catch (ObjectDisposedException)
            {
                // Expected during shutdown.
            }
            catch (Exception exception)
            {
                Debug.LogError(
                    $"[FOOTBALL WEB] Request processing failed: {exception.Message}"
                );
            }
        }
    }

    private void ProcessRequest(HttpListenerContext context)
    {
        string statusMessage = string.Empty;
        bool success = true;

        try
        {
            if (context.Request.HttpMethod == "POST")
            {
                string postData;

                using (StreamReader reader = new StreamReader(
                    context.Request.InputStream,
                    context.Request.ContentEncoding
                ))
                {
                    postData = reader.ReadToEnd();
                }

                ApplyPostOnMainThread(postData, out statusMessage, out success);
            }

            string html = GenerateHtmlPage(statusMessage, success);
            byte[] buffer = Encoding.UTF8.GetBytes(html);

            context.Response.StatusCode = 200;
            context.Response.ContentType = "text/html; charset=utf-8";
            context.Response.ContentLength64 = buffer.Length;

            using Stream output = context.Response.OutputStream;
            output.Write(buffer, 0, buffer.Length);
        }
        catch (Exception exception)
        {
            Debug.LogError(
                $"[FOOTBALL WEB] Failed to generate response: {exception.Message}"
            );

            try
            {
                context.Response.StatusCode = 500;
                context.Response.Close();
            }
            catch
            {
                // Ignore secondary shutdown errors.
            }
        }
    }

    private void ApplyPostOnMainThread(
        string postData,
        out string statusMessage,
        out bool success
    )
    {
        string resultMessage = "Configuration request timed out.";
        bool resultSuccess = false;

        var parsed =
            System.Web.HttpUtility.ParseQueryString(postData);

        string action = parsed["action"] ?? "apply_config";

        FootballGameMode gameMode =
            ParseGameMode(parsed["gameMode"]);

        FootballExperimentDeliveryMode deliveryMode =
            ParseDeliveryMode(parsed["deliveryMode"]);

        string scenarioId =
            parsed["scenarioId"] ?? "normal";

        string modelId =
            parsed["modelId"] ?? "auto_by_mode";

        bool fillEmptySlots =
            ParseCheckbox(parsed["fillEmptySlotsWithAI"]);

        int minimumClients =
            ParseInt(parsed["minimumClients"], 1);

        float matchDuration =
            ParseFloat(parsed["matchDuration"], 60f);

        float countdownSeconds =
            ParseFloat(parsed["countdownSeconds"], 3f);

        float goalBannerSeconds =
            ParseFloat(parsed["goalBannerSeconds"], 2f);

        using ManualResetEventSlim syncEvent =
            new ManualResetEventSlim(false);

        mainThreadActions.Enqueue(() =>
        {
            try
            {
                if (bootstrap == null)
                    bootstrap = FindFirstObjectByType<FootballServerBootstrap>();

                if (bootstrap == null)
                {
                    resultMessage = "FootballServerBootstrap not found.";
                    resultSuccess = false;
                    return;
                }

                bool applied = bootstrap.ApplyRuntimeConfiguration(
                    gameMode,
                    scenarioId,
                    deliveryMode,
                    modelId,
                    fillEmptySlots,
                    minimumClients,
                    matchDuration,
                    countdownSeconds,
                    goalBannerSeconds,
                    out string applyMessage
                );

                resultMessage = applyMessage;
                resultSuccess = applied;

                if (!applied)
                    return;

                if (action == "start_match")
                {
                    bool started =
                        bootstrap.StartConfiguredMatch(
                            out string startMessage
                        );

                    resultMessage =
                        $"{applyMessage} {startMessage}";

                    resultSuccess = started;
                }
            }
            finally
            {
                syncEvent.Set();
            }
        });

        syncEvent.Wait(TimeSpan.FromSeconds(5));

        statusMessage = resultMessage;
        success = resultSuccess;
    }

    private string GenerateHtmlPage(
        string statusMessage,
        bool success
    )
    {
        FootballRuntimeSnapshot snapshot =
            bootstrap != null
                ? bootstrap.GetRuntimeSnapshot()
                : new FootballRuntimeSnapshot
                {
                    phase = "Unavailable",
                    selectedScenarioId = "normal",
                    effectiveScenarioId = "normal",
                    selectedModelId = "auto_by_mode",
                    oneVsOneModelId = "football_1v1_final",
                    twoVsTwoModelId = "football_2v2_final",
                    gameMode = FootballGameMode.TwoVsTwo,
                    deliveryMode = FootballExperimentDeliveryMode.Manual,
                    fillEmptySlotsWithAI = true,
                    minimumClientsToStart = 1,
                    matchDurationSeconds = 60f,
                    countdownSeconds = 3f,
                    goalBannerSeconds = 2f
                };

        string statusHtml = string.IsNullOrWhiteSpace(statusMessage)
            ? string.Empty
            : $@"
                <div class='{(success ? "message success" : "message error")}'>
                    {WebUtility.HtmlEncode(statusMessage)}
                </div>";

        string selected1v1 =
            snapshot.gameMode == FootballGameMode.OneVsOne
                ? "selected"
                : string.Empty;

        string selected2v2 =
            snapshot.gameMode == FootballGameMode.TwoVsTwo
                ? "selected"
                : string.Empty;

        string selectedManual =
            snapshot.deliveryMode == FootballExperimentDeliveryMode.Manual
                ? "selected"
                : string.Empty;

        string selectedBlind =
            snapshot.deliveryMode == FootballExperimentDeliveryMode.BlindRandomized
                ? "selected"
                : string.Empty;

        string selectedAiFill =
            snapshot.deliveryMode == FootballExperimentDeliveryMode.AiFillTest
                ? "selected"
                : string.Empty;

        string selectedNormal =
            snapshot.selectedScenarioId == "normal"
                ? "selected"
                : string.Empty;

        string selectedBadNoTakeover =
            snapshot.selectedScenarioId == "bad_without_takeover"
                ? "selected"
                : string.Empty;

        string selectedBadTakeover =
            snapshot.selectedScenarioId == "bad_with_takeover"
                ? "selected"
                : string.Empty;

        string selectedAutoModel =
            snapshot.selectedModelId == "auto_by_mode"
                ? "selected"
                : string.Empty;

        string selected1v1Model =
            snapshot.selectedModelId == snapshot.oneVsOneModelId
                ? "selected"
                : string.Empty;

        string selected2v2Model =
            snapshot.selectedModelId == snapshot.twoVsTwoModelId
                ? "selected"
                : string.Empty;

        string checkedAiFill =
            snapshot.fillEmptySlotsWithAI
                ? "checked"
                : string.Empty;

        string serverState =
            snapshot.serverRunning ? "Running" : "Stopped";

        string effectiveScenario =
            string.IsNullOrWhiteSpace(snapshot.effectiveScenarioId)
                ? "Not selected yet"
                : snapshot.effectiveScenarioId;

        return $@"
<!DOCTYPE html>
<html>
<head>
    <meta charset='utf-8'>
    <title>Football Server Admin</title>

    <style>
        body {{
            margin: 0;
            padding: 30px;
            font-family: Arial, sans-serif;
            color: #263238;
            background: #eef2f6;
        }}

        .container {{
            max-width: 760px;
            margin: 0 auto;
            padding: 26px;
            background: white;
            border-radius: 12px;
            box-shadow: 0 6px 20px rgba(0, 0, 0, 0.10);
        }}

        h1 {{
            margin-top: 0;
            color: #1565c0;
        }}

        h2 {{
            margin-top: 28px;
            border-bottom: 1px solid #dde3e8;
            padding-bottom: 8px;
        }}

        .status-grid {{
            display: grid;
            grid-template-columns: 1fr 1fr;
            gap: 8px 18px;
            padding: 16px;
            background: #f4f7fa;
            border-radius: 8px;
        }}

        .field {{
            margin-bottom: 17px;
        }}

        label {{
            display: block;
            margin-bottom: 6px;
            font-weight: bold;
        }}

        input, select {{
            box-sizing: border-box;
            width: 100%;
            padding: 10px;
            border: 1px solid #bcc7d1;
            border-radius: 6px;
            font-size: 15px;
        }}

        .checkbox-row {{
            display: flex;
            align-items: center;
            gap: 10px;
        }}

        .checkbox-row input {{
            width: auto;
        }}

        .checkbox-row label {{
            margin: 0;
        }}

        .buttons {{
            display: grid;
            grid-template-columns: 1fr 1fr;
            gap: 12px;
            margin-top: 24px;
        }}

        button {{
            padding: 12px;
            border: 0;
            border-radius: 7px;
            color: white;
            font-size: 16px;
            cursor: pointer;
        }}

        .apply-button {{
            background: #546e7a;
        }}

        .start-button {{
            background: #2e7d32;
        }}

        .message {{
            margin-bottom: 20px;
            padding: 12px;
            border-radius: 6px;
        }}

        .success {{
            color: #155724;
            background: #d4edda;
        }}

        .error {{
            color: #721c24;
            background: #f8d7da;
        }}

        .blind-note {{
            margin-top: 8px;
            padding: 10px;
            color: #5d4037;
            background: #fff3e0;
            border-radius: 6px;
            font-size: 14px;
        }}
    </style>
</head>

<body>
<div class='container'>
    <h1>Football Server Control Panel</h1>

    {statusHtml}

    <h2>Server status</h2>

    <div class='status-grid'>
        <div><strong>Server:</strong> {serverState}</div>
        <div><strong>Phase:</strong> {snapshot.phase}</div>

        <div><strong>UDP port:</strong> {snapshot.serverPort}</div>
        <div><strong>WebUI port:</strong> {snapshot.webAdminPort}</div>

        <div><strong>Connected clients:</strong> {snapshot.connectedClients}</div>
        <div><strong>Required clients:</strong> {snapshot.minimumClientsToStart}</div>

        <div><strong>Selected scenario:</strong> {snapshot.selectedScenarioId}</div>
        <div><strong>Effective scenario:</strong> {effectiveScenario}</div>
    </div>

    <h2>Match configuration</h2>

    <form method='POST'>
        <div class='field'>
            <label for='gameMode'>Game mode</label>
            <select id='gameMode' name='gameMode'>
                <option value='1v1' {selected1v1}>1v1</option>
                <option value='2v2' {selected2v2}>2v2</option>
            </select>
        </div>

        <div class='field'>
            <label for='scenarioId'>Network scenario</label>
            <select id='scenarioId' name='scenarioId'>
                <option value='normal' {selectedNormal}>Normal</option>

                <option value='bad_without_takeover' {selectedBadNoTakeover}>
                    Degraded without takeover
                </option>

                <option value='bad_with_takeover' {selectedBadTakeover}>
                    Degraded with AI takeover
                </option>
            </select>
        </div>

        <div class='field'>
            <label for='deliveryMode'>Experiment delivery mode</label>
            <select id='deliveryMode' name='deliveryMode'>
                <option value='manual' {selectedManual}>
                    Manual
                </option>

                <option value='blind_randomized' {selectedBlind}>
                    Blind randomized scenario
                </option>

                <option value='ai_fill_test' {selectedAiFill}>
                    AI fill test
                </option>
            </select>

            <div class='blind-note'>
                In blind randomized mode, the effective scenario is selected
                server-side when Start Match is pressed. The client HUD does
                not receive the scenario label.
            </div>
        </div>

        <div class='field'>
            <label for='modelId'>AI model</label>
            <select id='modelId' name='modelId'>
                <option value='auto_by_mode' {selectedAutoModel}>
                    Automatic by game mode
                </option>

                <option value='{WebUtility.HtmlEncode(snapshot.oneVsOneModelId)}'
                        {selected1v1Model}>
                    {WebUtility.HtmlEncode(snapshot.oneVsOneModelId)}
                </option>

                <option value='{WebUtility.HtmlEncode(snapshot.twoVsTwoModelId)}'
                        {selected2v2Model}>
                    {WebUtility.HtmlEncode(snapshot.twoVsTwoModelId)}
                </option>
            </select>
        </div>

        <div class='field checkbox-row'>
            <input
                type='checkbox'
                id='fillEmptySlotsWithAI'
                name='fillEmptySlotsWithAI'
                {checkedAiFill}
            >

            <label for='fillEmptySlotsWithAI'>
                Fill empty player slots with AI
            </label>
        </div>

        <div class='field'>
            <label for='minimumClients'>Minimum connected clients</label>
            <input
                type='number'
                id='minimumClients'
                name='minimumClients'
                min='1'
                max='4'
                value='{snapshot.minimumClientsToStart}'
            >
        </div>

        <div class='field'>
            <label for='matchDuration'>Match duration in seconds</label>
            <input
                type='number'
                id='matchDuration'
                name='matchDuration'
                min='10'
                max='600'
                step='1'
                value='{snapshot.matchDurationSeconds:0}'
            >
        </div>

        <div class='field'>
            <label for='countdownSeconds'>Kickoff countdown</label>
            <input
                type='number'
                id='countdownSeconds'
                name='countdownSeconds'
                min='0'
                max='20'
                step='0.5'
                value='{snapshot.countdownSeconds:0.0}'
            >
        </div>

        <div class='field'>
            <label for='goalBannerSeconds'>Goal banner duration</label>
            <input
                type='number'
                id='goalBannerSeconds'
                name='goalBannerSeconds'
                min='0'
                max='10'
                step='0.5'
                value='{snapshot.goalBannerSeconds:0.0}'
            >
        </div>

        <div class='buttons'>
            <button
                class='apply-button'
                type='submit'
                name='action'
                value='apply_config'>
                Apply configuration
            </button>

            <button
                class='start-button'
                type='submit'
                name='action'
                value='start_match'>
                Apply and start match
            </button>
        </div>
    </form>
</div>
</body>
</html>";
    }

    private FootballGameMode ParseGameMode(string value)
    {
        return string.Equals(
            value,
            "1v1",
            StringComparison.OrdinalIgnoreCase
        )
            ? FootballGameMode.OneVsOne
            : FootballGameMode.TwoVsTwo;
    }

    private FootballExperimentDeliveryMode ParseDeliveryMode(string value)
    {
        if (string.Equals(
            value,
            "blind_randomized",
            StringComparison.OrdinalIgnoreCase
        ))
        {
            return FootballExperimentDeliveryMode.BlindRandomized;
        }

        if (string.Equals(
            value,
            "ai_fill_test",
            StringComparison.OrdinalIgnoreCase
        ))
        {
            return FootballExperimentDeliveryMode.AiFillTest;
        }

        return FootballExperimentDeliveryMode.Manual;
    }

    private bool ParseCheckbox(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;

        return
            value.Equals("on", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("true", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("1");
    }

    private int ParseInt(string value, int fallback)
    {
        return int.TryParse(value, out int parsed)
            ? parsed
            : fallback;
    }

    private float ParseFloat(string value, float fallback)
    {
        return float.TryParse(
            value,
            System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture,
            out float parsed
        )
            ? parsed
            : fallback;
    }

    private void OnDestroy()
    {
        isRunning = false;

        if (listener != null)
        {
            try
            {
                listener.Stop();
                listener.Close();
            }
            catch
            {
                // Ignore shutdown errors.
            }
        }

        if (serverThread != null && serverThread.IsAlive)
            serverThread.Join(500);
    }
}

