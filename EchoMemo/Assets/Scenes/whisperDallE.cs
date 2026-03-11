using OpenAI;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Networking;
using System.Threading.Tasks;
using Samples.Whisper;

public class WhisperDalle : MonoBehaviour
{
    [Header("UI")]
    public Button recordButton;
    public Text recordButtonText;
    public Image progressBar;
    public Text message;
    public Dropdown dropdown;
    public Image outputImage;
    public GameObject loadingLabel;

    [Header("Recording")]
    public int maxDuration = 10;
    public int frequency = 44100;

    private readonly string fileName = "output.wav";

    private AudioClip clip;
    private bool isRecording = false;
    private float time;

    private OpenAIApi openai = new OpenAIApi();

    void Start()
    {
        dropdown.options.Clear();

        foreach (var device in Microphone.devices)
        {
            dropdown.options.Add(new Dropdown.OptionData(device));
        }

        if (dropdown.options.Count == 0)
        {
            dropdown.options.Add(new Dropdown.OptionData("No microphone found"));
            recordButton.interactable = false;
            message.text = "No microphone detected.";
            return;
        }

        recordButton.onClick.AddListener(ToggleRecording);
        dropdown.onValueChanged.AddListener(ChangeMicrophone);

        int index = PlayerPrefs.GetInt("user-mic-device-index", 0);
        index = Mathf.Clamp(index, 0, dropdown.options.Count - 1);
        dropdown.SetValueWithoutNotify(index);

        recordButtonText.text = "Start Recording";
        progressBar.fillAmount = 0;
    }

    void ChangeMicrophone(int index)
    {
        PlayerPrefs.SetInt("user-mic-device-index", index);
    }

    void ToggleRecording()
    {
        if (!isRecording)
        {
            StartRecording();
        }
        else
        {
            StopRecordingAndProcess();
        }
    }

    void StartRecording()
    {
        int index = PlayerPrefs.GetInt("user-mic-device-index", 0);
        string deviceName = dropdown.options[index].text;

        outputImage.sprite = null;
        progressBar.fillAmount = 0;
        time = 0f;
        isRecording = true;

        message.text = "Recording... Click again to stop.";

        clip = Microphone.Start(deviceName, false, maxDuration, frequency);

        recordButtonText.text = "Stop Recording";
    }

    async void StopRecordingAndProcess()
    {
        if (!isRecording) return;

        isRecording = false;

        recordButtonText.text = "Start Recording";

        message.text = "Stopping recording...";

        int index = PlayerPrefs.GetInt("user-mic-device-index", 0);
        string deviceName = dropdown.options[index].text;

        int samplePosition = Microphone.GetPosition(deviceName);
        Microphone.End(deviceName);

        if (samplePosition <= 0)
        {
            message.text = "No audio recorded.";
            return;
        }

        AudioClip trimmedClip = TrimClip(clip, samplePosition);

        await TranscribeAndGenerate(trimmedClip);
    }

    async Task TranscribeAndGenerate(AudioClip recordedClip)
    {
        recordButton.interactable = false;
        dropdown.interactable = false;
        loadingLabel.SetActive(true);

        message.text = "Transcribing...";

        byte[] data = SaveWav.Save(fileName, recordedClip);

        var transcriptionRequest = new CreateAudioTranscriptionsRequest
        {
            FileData = new FileData() { Data = data, Name = "audio.wav" },
            Model = "whisper-1",
            Language = "en"
        };

        try
        {
            var transcription = await openai.CreateAudioTranscription(transcriptionRequest);

            string prompt = transcription.Text;
            message.text = prompt;

            if (string.IsNullOrWhiteSpace(prompt))
            {
                message.text = "No speech detected.";
                return;
            }

            await GenerateImage(prompt);
        }
        catch (System.Exception e)
        {
            Debug.LogError(e);
            message.text = "Transcription failed.";
        }
        finally
        {
            recordButton.interactable = true;
            dropdown.interactable = true;
            loadingLabel.SetActive(false);
        }
    }

    async Task GenerateImage(string prompt)
    {
        message.text = "Generating image...";

        var response = await openai.CreateImage(new CreateImageRequest
        {
            Prompt = prompt,
            Size = ImageSize.Size256
        });

        if (response.Data == null || response.Data.Count == 0)
        {
            message.text = "No image generated.";
            return;
        }

        using (UnityWebRequest request = UnityWebRequestTexture.GetTexture(response.Data[0].Url))
        {
            var operation = request.SendWebRequest();

            while (!operation.isDone)
                await Task.Yield();

            if (request.result != UnityWebRequest.Result.Success)
            {
                message.text = "Image download failed.";
                return;
            }

            Texture2D texture = DownloadHandlerTexture.GetContent(request);

            Sprite sprite = Sprite.Create(
                texture,
                new Rect(0, 0, texture.width, texture.height),
                new Vector2(0.5f, 0.5f)
            );

            outputImage.sprite = sprite;
            message.text = "Image generated!";
        }
    }

    void Update()
    {
        if (!isRecording) return;

        int index = PlayerPrefs.GetInt("user-mic-device-index", 0);
        string deviceName = dropdown.options[index].text;

        int position = Microphone.GetPosition(deviceName);

        if (position > 0 && clip != null)
        {
            float currentTime = position / (float)frequency;
            progressBar.fillAmount = currentTime / maxDuration;
        }

        time += Time.deltaTime;

        if (time >= maxDuration)
        {
            StopRecordingAndProcess();
        }
    }

    AudioClip TrimClip(AudioClip originalClip, int lengthSamples)
    {
        float[] data = new float[lengthSamples * originalClip.channels];
        originalClip.GetData(data, 0);

        AudioClip newClip = AudioClip.Create(
            "trimmed",
            lengthSamples,
            originalClip.channels,
            originalClip.frequency,
            false
        );

        newClip.SetData(data, 0);
        return newClip;
    }
}