using OpenAI;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Networking;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;

public class ContinuousSpeechSummaryImage : MonoBehaviour
{
    [Header("UI")]
    public Button startSessionButton;
    public Button finishSessionButton;
    public Dropdown microphoneDropdown;
    public Text statusText;
    public Text transcriptText;
    public Text summaryText;
    public Image outputImage;
    public GameObject loadingLabel;

    [Header("Recording")]
    public int sampleRate = 44100;
    public int loopLengthSeconds = 30;     // 麦克风循环缓存长度
    public int chunkDurationSeconds = 5;   // 每几秒切一段送去 Whisper
    public int maxTranscriptCharacters = 5000;
    
    public Texture2D circleMaskTexture; // 请在 Inspector 中拖入那个模糊边缘的圆圈图片

    private OpenAIApi openai = new OpenAIApi();

    private AudioClip micClip;
    private string currentMicDevice;
    private bool sessionRunning = false;
    private int lastSamplePosition = 0;

    private StringBuilder fullTranscript = new StringBuilder();
    private bool isProcessingChunk = false;

    private Coroutine recordingCoroutine;

    private void Start()
    {
        SetupMicrophones();

        startSessionButton.onClick.AddListener(StartSession);
        finishSessionButton.onClick.AddListener(FinishSession);

        finishSessionButton.interactable = false;

        if (statusText != null)
            statusText.text = "Ready.";
    }

    private void SetupMicrophones()
    {
        microphoneDropdown.options.Clear();

        foreach (var device in Microphone.devices)
        {
            microphoneDropdown.options.Add(new Dropdown.OptionData(device));
        }

        if (microphoneDropdown.options.Count == 0)
        {
            microphoneDropdown.options.Add(new Dropdown.OptionData("No microphone found"));
            startSessionButton.interactable = false;
            finishSessionButton.interactable = false;

            if (statusText != null)
                statusText.text = "No microphone detected.";
            return;
        }

        int savedIndex = PlayerPrefs.GetInt("user-mic-device-index", 0);
        savedIndex = Mathf.Clamp(savedIndex, 0, microphoneDropdown.options.Count - 1);
        microphoneDropdown.SetValueWithoutNotify(savedIndex);

        microphoneDropdown.onValueChanged.AddListener(index =>
        {
            PlayerPrefs.SetInt("user-mic-device-index", index);
        });
    }

    private void StartSession()
    {
        if (sessionRunning) return;

        if (microphoneDropdown.options.Count == 0)
        {
            statusText.text = "No microphone available.";
            return;
        }

        int micIndex = PlayerPrefs.GetInt("user-mic-device-index", 0);
        micIndex = Mathf.Clamp(micIndex, 0, microphoneDropdown.options.Count - 1);
        currentMicDevice = microphoneDropdown.options[micIndex].text;

        if (string.IsNullOrEmpty(currentMicDevice) || currentMicDevice == "No microphone found")
        {
            statusText.text = "Please select a valid microphone.";
            return;
        }

        fullTranscript.Clear();
        transcriptText.text = "";
        summaryText.text = "";
        outputImage.sprite = null;

        micClip = Microphone.Start(currentMicDevice, true, loopLengthSeconds, sampleRate);

        if (micClip == null)
        {
            statusText.text = "Failed to start microphone.";
            return;
        }

        sessionRunning = true;
        lastSamplePosition = 0;

        startSessionButton.interactable = false;
        finishSessionButton.interactable = true;
        microphoneDropdown.interactable = false;

        statusText.text = "Listening continuously...";

        recordingCoroutine = StartCoroutine(CaptureChunksContinuously());
    }

    private async void FinishSession()
    {
        if (!sessionRunning) return;

        sessionRunning = false;

        if (recordingCoroutine != null)
            StopCoroutine(recordingCoroutine);

        int currentPosition = Microphone.GetPosition(currentMicDevice);

        // 最后一小段还没处理的话，处理掉
        if (currentPosition != lastSamplePosition && !isProcessingChunk)
        {
            AudioClip finalChunk = ExtractChunkFromLoopClip(micClip, lastSamplePosition, currentPosition);
            if (finalChunk != null)
            {
                await ProcessChunk(finalChunk);
            }
        }

        Microphone.End(currentMicDevice);

        startSessionButton.interactable = true;
        finishSessionButton.interactable = false;
        microphoneDropdown.interactable = true;

        if (fullTranscript.Length == 0)
        {
            statusText.text = "No speech detected.";
            return;
        }

        await SummarizeAndGenerateImage();
    }

    private IEnumerator CaptureChunksContinuously()
    {
        while (sessionRunning)
        {
            yield return new WaitForSeconds(chunkDurationSeconds);

            if (!sessionRunning || isProcessingChunk)
                continue;

            int currentPosition = Microphone.GetPosition(currentMicDevice);

            if (currentPosition < 0 || micClip == null)
                continue;

            AudioClip chunk = ExtractChunkFromLoopClip(micClip, lastSamplePosition, currentPosition);

            lastSamplePosition = currentPosition;

            if (chunk != null)
            {
                _ = ProcessChunk(chunk);
            }
        }
    }

    /// <summary>
    /// 从循环录音缓存里提取一段音频
    /// </summary>
    private AudioClip ExtractChunkFromLoopClip(AudioClip sourceClip, int startSample, int endSample)
    {
        if (sourceClip == null) return null;

        int channels = sourceClip.channels;
        int totalSamples = sourceClip.samples;

        if (startSample == endSample) return null;

        List<float> chunkData = new List<float>();

        if (endSample > startSample)
        {
            int sampleCount = endSample - startSample;
            float[] data = new float[sampleCount * channels];
            sourceClip.GetData(data, startSample);
            chunkData.AddRange(data);
        }
        else
        {
            // 处理 loop 发生回绕的情况
            int firstPartSamples = totalSamples - startSample;
            float[] firstData = new float[firstPartSamples * channels];
            sourceClip.GetData(firstData, startSample);
            chunkData.AddRange(firstData);

            int secondPartSamples = endSample;
            if (secondPartSamples > 0)
            {
                float[] secondData = new float[secondPartSamples * channels];
                sourceClip.GetData(secondData, 0);
                chunkData.AddRange(secondData);
            }
        }

        if (chunkData.Count == 0) return null;

        int lengthSamples = chunkData.Count / channels;

        AudioClip newClip = AudioClip.Create(
            "chunk_clip",
            lengthSamples,
            channels,
            sourceClip.frequency,
            false
        );

        newClip.SetData(chunkData.ToArray(), 0);
        return newClip;
    }

    private async Task ProcessChunk(AudioClip chunkClip)
    {
        if (chunkClip == null) return;

        isProcessingChunk = true;

        if (loadingLabel != null)
            loadingLabel.SetActive(true);

        statusText.text = "Transcribing speech chunk...";

        try
        {
            byte[] wavData = SaveWav.Save("chunk.wav", chunkClip);

            var transcriptionRequest = new CreateAudioTranscriptionsRequest
            {
                FileData = new FileData
                {
                    Data = wavData,
                    Name = "chunk.wav"
                },
                Model = "whisper-1",
                Language = "en"
            };

            var transcription = await openai.CreateAudioTranscription(transcriptionRequest);

            if (transcription is { Text: not null } && !string.IsNullOrWhiteSpace(transcription.Text))
            {
                string newText = transcription.Text.Trim();

                if (fullTranscript.Length > 0)
                    fullTranscript.Append(" ");

                fullTranscript.Append(newText);

                if (transcriptText != null)
                {
                    string display = fullTranscript.ToString();
                    if (display.Length > maxTranscriptCharacters)
                    {
                        display = display.Substring(display.Length - maxTranscriptCharacters);
                    }

                    transcriptText.text = display;
                }

                statusText.text = "Listening continuously...";
            }
            else
            {
                statusText.text = "No speech detected in this chunk.";
            }
        }
        catch (System.Exception e)
        {
            Debug.LogError("Chunk transcription failed: " + e.Message);
            statusText.text = "Chunk transcription failed.";
        }
        finally
        {
            isProcessingChunk = false;

            if (loadingLabel != null)
                loadingLabel.SetActive(false);
        }
    }

    private Texture2D ApplyMask(Texture2D source, Texture2D mask)
    {
        // 创建一个新的 RGBA32 格式纹理，确保支持透明通道
        Texture2D result = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false);

        // 如果 mask 和 source 大小不一致，先将 mask 缩放到 source 的大小
        RenderTexture rt = RenderTexture.GetTemporary(source.width, source.height);
        Graphics.Blit(mask, rt);
        RenderTexture previous = RenderTexture.active;
        RenderTexture.active = rt;
        Texture2D scaledMask = new Texture2D(source.width, source.height);
        scaledMask.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0);
        scaledMask.Apply();
        RenderTexture.active = previous;
        RenderTexture.ReleaseTemporary(rt);

        Color[] sourcePixels = source.GetPixels();
        Color[] maskPixels = scaledMask.GetPixels();
        Color[] resultPixels = new Color[sourcePixels.Length];

        for (int i = 0; i < sourcePixels.Length; i++)
        {
            resultPixels[i] = sourcePixels[i];
            // 核心：将原图的 Alpha 和遮罩图的 Alpha 相乘实现虚化
            resultPixels[i].a = sourcePixels[i].a * maskPixels[i].a;
        }

        result.SetPixels(resultPixels);
        result.Apply();
        return result;
    }

    private async Task SummarizeAndGenerateImage()
    {
        if (loadingLabel != null)
            loadingLabel.SetActive(true);

        startSessionButton.interactable = false;
        finishSessionButton.interactable = false;
        microphoneDropdown.interactable = false;

        try
        {
            statusText.text = "Summarizing full speech...";

            string transcript = fullTranscript.ToString();

            // ================= 新的风格化 Prompt（重点在此） =================
            // 我们通过指示 GPT 包含一组非常具体的风格词汇（复古胶片、软焦、运动模糊、低保真）
            // 来复现你提供的参考图的独特艺术效果。
            string summaryPrompt =
      "Analyze the following spoken content. " +
      "Create a single, vivid, and highly descriptive visual sentence, between 20 to 30 words, " +
      "highlighting the most unique subject mentioned. " +
      "You MUST explicitly include *all* of the following keywords to enforce a faded, low-saturation retro style: " +
      "'dreamy soft focus', 'unintentional motion blurred', 'vintage analog film photography style', " +
      "'desaturated muted colors', 'faded aesthetic', 'lo-fi look', and 'faint color bleed'. " +
      "Ensure the subject is central but the colors are intentionally dull and retro. " +
      "Return *only* the single descriptive sentence.\n\n" +
      "Spoken content:\n" + transcript;
            // ================================================================

            var chatRequest = new CreateChatCompletionRequest
            {
                Model = "gpt-4o-mini", // 或者使用 gpt-4o 如果可用
                Messages = new List<ChatMessage>()
                {
                    new ChatMessage()
                    {
                        Role = "system",
                        Content = "You are a specialized agent who creates single-sentence, specific visual generation prompts from longer spoken content. You strictly enforce a retro-analog-film-blur art style in all output descriptions."
                    },
                    new ChatMessage()
                    {
                        Role = "user",
                        Content = summaryPrompt
                    }
                },
                Temperature = 0.8f,
                MaxTokens = 100
            };

            var chatResponse = await openai.CreateChatCompletion(chatRequest);

            if ((object)chatResponse != null && chatResponse.Choices.Count > 0)
            {
                string summary = chatResponse.Choices[0].Message.Content.Trim();

                if (summaryText != null)
                    summaryText.text = summary;

                statusText.text = "Generating image from summary...";

                // 使用这个包含特定模糊风格的总结来生成图片
                await GenerateImage(summary);
            }
            else
            {
                Debug.LogError("No chat completion response.");
                statusText.text = "Summary generation failed (no response).";
            }

            statusText.text = "Done.";
        }
        catch (System.Exception e)
        {
            Debug.LogError("Summarize/generate failed: " + e.Message);
            statusText.text = "Summary or image generation failed.";
        }
        finally
        {
            if (loadingLabel != null)
                loadingLabel.SetActive(false);

            startSessionButton.interactable = true;
            microphoneDropdown.interactable = true;
        }
    }

    private async Task GenerateImage(string prompt)
    {
        try
        {
            var imageRequest = new CreateImageRequest
            {
                Prompt = prompt,
                Size = ImageSize.Size512
            };

            var response = await openai.CreateImage(imageRequest);

            if ( response.Data is null || response.Data.Count == 0)
            {

                statusText.text = "No image was generated.";
                return;
            }

            using (UnityWebRequest request = UnityWebRequestTexture.GetTexture(response.Data[0].Url))
            {
                var operation = request.SendWebRequest();

                while (!operation.isDone)
                    await Task.Yield();

                if (request.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogError("Image download failed: " + request.error);
                    statusText.text = "Image download failed.";
                    return;
                }

              
                Texture2D rawTexture = DownloadHandlerTexture.GetContent(request);
                if (circleMaskTexture != null)
                {
                    // 应用遮罩，将正方形变为边缘虚化的圆形
                    rawTexture = ApplyMask(rawTexture, circleMaskTexture);
                }

                Sprite sprite = Sprite.Create(
                    rawTexture,
                    new Rect(0, 0, rawTexture.width, rawTexture.height),
                    new Vector2(0.5f, 0.5f)
                );

                outputImage.sprite = sprite;
            }
        }
        catch (System.Exception e)
        {
            Debug.LogError("Image generation failed: " + e.Message);
            statusText.text = "Image generation failed.";
        }
    }
}