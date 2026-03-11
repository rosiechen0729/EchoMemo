using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Unity.EditorCoroutines.Editor;
using UnityEngine;
using UnityEngine.Networking;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace FernandoOlea.GPT.ApiWindow {
    public class GPT3ApiWindow : EditorWindow {

        private string windowTitle = "OpenAI Editor Window";
        private int m_SelectedTab = 0;

        #region Const vars

        private const string API_URL_Completions = "https://api.openai.com/v1/completions";
        private const string API_URL_Images = "https://api.openai.com/v1/images/generations";
        private const float DavinciPrice = 0.02f;
        private const float CuriePrice = 0.02f;
        private const float BabbagePrice = 0.0005f;
        private const float AdaPrice = 0.0004f;

        #endregion

        #region General Vars

        private CompletionRequest completionRequest;
        private CompletionResponse completionResponse;
        private ModelType modelType;

        private string modelTypeTT =
            "ID of the model to use. You can use the List models API to see all of your available models, or see our Model overview for descriptions of them.";

        private string prompt;
        private bool withMemory = true;
        private int memoryTokens = 1000;
        private int maxTokens = 64;

        private string maxTokensTT =
            "The maximum number of tokens to generate in the completion. \nThe token count of your prompt plus max_tokens cannot exceed the model's context length. Most models have a context length of 2048 tokens (except for the newest models, which support 4096).";

        private float temperature = 1;

        private string temperatureTT =
            "What sampling temperature to use. Higher values means the model will take more risks. Try 0.9 for more creative applications, and 0 (argmax sampling) for ones with a well-defined answer.";

        private string responseText;
        private string finishReason;
        private int spentTokens;
        private float spentDollars;
        private string memoryPrompt;

        #endregion

        #region Images Vars

        private ImageRequest imageRequest;

        public string promptImage;
        public int imageNumber;
        private string imageNumberTT = "The number of images to generate. Must be between 1 and 10.";
        public SizeType imageSizeType;
        public string imageSize;

        public List<string> imagesUrls = new List<string>();
        public List<Texture2D> imagesTextures = new List<Texture2D>();

        #endregion

        #region Config Vars

        private ConfigOpenAI configOpenAI;

        #endregion

        #region UI Methods

        [MenuItem("Tools/Open OpenAI Editor Window")]
        public static void OpenWindow() {
            GPT3ApiWindow window = (GPT3ApiWindow)GetWindow(typeof(GPT3ApiWindow));
            window.Show();
        }

        private void OnEnable() {
            titleContent = new GUIContent(windowTitle);
            GetConfigInfo();
        }

        private void OnGUI() {
            m_SelectedTab = GUILayout.Toolbar(m_SelectedTab, new[] {"Completion", "Images", "Config"});
            switch (m_SelectedTab) {
                case 0:
                    OnCompletionGUI();
                    break;
                case 1:
                    OnImagesGUI();
                    break;
                case 2:
                    OnConfigGUI();
                    break;
            }
        }

        Vector2 scroll;
        Vector2 scroll2;
        Vector2 scroll3;

        private void OnCompletionGUI() {
            EditorGUILayout.LabelField("Completion", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Prompt:");
            prompt = EditorGUILayout.TextArea(prompt, GUILayout.Height(60));
            EditorGUILayout.BeginHorizontal();
            EditorGUI.BeginChangeCheck();
            withMemory = EditorGUILayout.Toggle(new GUIContent("With Memory:", "Attention: Uses more tokens!"), withMemory);
            if (EditorGUI.EndChangeCheck()) {
                memoryPrompt = withMemory ? memoryPrompt : "";
            }
            memoryTokens = EditorGUILayout.IntField(new GUIContent("Memory Characters:", "How much characters have to remember"), memoryTokens);
            if (memoryPrompt != "" && GUILayout.Button("Reset Memory")) {
                memoryPrompt = "";
            }
            EditorGUILayout.EndHorizontal();
            modelType = (ModelType)EditorGUILayout.EnumPopup(new GUIContent("Model:", modelTypeTT), modelType);
            maxTokens = EditorGUILayout.IntField(new GUIContent("Max Tokens:", maxTokensTT), maxTokens);
            temperature = EditorGUILayout.Slider(new GUIContent("Temperature:", temperatureTT), temperature, 0, 2);
            if (!sending && GUILayout.Button("Send")) {
                SendGeneral();
            }
            if (sending && GUILayout.Button("Waiting for response...")) {
            }

            GUILayout.Space(20);
            scroll = EditorGUILayout.BeginScrollView(scroll);
            GUIStyle style = new GUIStyle(EditorStyles.textArea);
            style.wordWrap = true;
            if (responseText != null) {
                responseText = EditorGUILayout.TextArea(responseText, style, GUILayout.Height(position.height + responseText.Split('\n').Length * 8));
            }
            EditorGUILayout.EndScrollView();
            EditorGUILayout.LabelField("Finish Reason: " + finishReason);
            EditorGUILayout.LabelField("Spent Tokens: " + spentTokens);
            EditorGUILayout.LabelField("Spent Dollars: " + spentDollars.ToString("F4") + " $ (estimate)");
            EditorGUILayout.LabelField("Total Dollars accumulated: " + configOpenAI.totalSpentDollars.ToString("F4") + " $ (estimate)",
                EditorStyles.boldLabel);
        }

        private void OnImagesGUI() {
            EditorGUILayout.LabelField("Images", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Prompt:");
            promptImage = EditorGUILayout.TextArea(promptImage, GUILayout.Height(60));
            imageNumber = (int)EditorGUILayout.Slider(new GUIContent("Image Count:", temperatureTT), imageNumber, 1, 10);
            imageSizeType = (SizeType)EditorGUILayout.EnumPopup(
                new GUIContent("Size:", "Image Size:\nSmall: 256x256 \nMedium: 512x512 \nLarge: 1024x1024"), imageSizeType);
            if (!sending && GUILayout.Button("Get Images")) {
                SendImageRequest();
            }
            if (sending && GUILayout.Button("Waiting for Images...")) {
            }

            EditorGUILayout.Space(30);
            int index = 0;
            int size = GetSizeIntFromImageSizeType((int)imageSizeType);

            EditorGUILayout.LabelField("Spent Dollars: " + spentDollars.ToString("F4") + " $ (estimate)");
            EditorGUILayout.LabelField("Total Dollars accumulated: (Approx.)" + configOpenAI.totalSpentDollars.ToString("F4") + " $ (estimate)",
                EditorStyles.boldLabel);


            scroll = EditorGUILayout.BeginScrollView(scroll, true, true, GUILayout.Width(position.width), GUILayout.Height(position.height - 275));
            GUILayout.Label("", GUILayout.Width(25 * imagesTextures.Count + size * imagesTextures.Count), GUILayout.Height(size));
            imagesTextures.ForEach(texture => {
                EditorGUI.DrawPreviewTexture(new Rect(25 * index + size * index, 0, size, size), texture);
                index++;
            });
            EditorGUILayout.EndScrollView();
        }

        private void OnConfigGUI() {
            EditorGUI.BeginChangeCheck();
            configOpenAI.apiKey = EditorGUILayout.TextField("Api Key: ", configOpenAI.apiKey);
            if (EditorGUI.EndChangeCheck()) {
                SaveConfigInfo();
            }
        }

        #endregion

        #region Completion

        private bool sending;

        private void SendGeneral() {
            completionRequest = new CompletionRequest();
            if (withMemory) {
                if (memoryPrompt == "") memoryPrompt = responseText;
                memoryPrompt += "\n" + prompt;
                if (memoryPrompt.Length > memoryTokens) {
                    memoryPrompt = memoryPrompt.Substring(memoryPrompt.Length - memoryTokens, memoryTokens);
                }
                completionRequest.prompt = memoryPrompt;
            } else {
                completionRequest.prompt = prompt;
            }
            completionRequest.modelType = modelType;
            completionRequest.max_tokens = maxTokens;
            completionRequest.temperature = temperature;
            completionRequest.apiKey = configOpenAI.apiKey;
            sending = true;
            GetCompletion(completionRequest, (completionResponse) => ReceiveCompletion(completionResponse));
        }

        public void GetCompletion(CompletionRequest completionRequest, Action<CompletionResponse> callback) {
            EditorCoroutineUtility.StartCoroutine(GetCompletionClassCoroutine(completionRequest, callback), this);
        }

        private IEnumerator GetCompletionClassCoroutine(CompletionRequest completionRequest, Action<CompletionResponse> callback) {
            completionRequest.model = GetModelFromType(completionRequest);
            string jsonData = JsonUtility.ToJson(completionRequest);
            string jsonDat2 = "{\"model\": \"text-davinci-003\", \"prompt\": \"" + completionRequest.prompt + "\", \"max_tokens\": " +
                              completionRequest.max_tokens + ", \"temperature\": 0}";
            byte[] postData = Encoding.UTF8.GetBytes(jsonData);

            using (UnityWebRequest www = UnityWebRequest.PostWwwForm(API_URL_Completions, "")) {
                www.uploadHandler = new UploadHandlerRaw(postData);
                www.downloadHandler = new DownloadHandlerBuffer();
                www.SetRequestHeader("Content-Type", "application/json");
                www.SetRequestHeader("Authorization", $"Bearer {completionRequest.apiKey}");

                yield return www.SendWebRequest();

                if (www.isNetworkError || www.isHttpError) {
                    Debug.Log(www.error);
                } else {
                    string response = www.downloadHandler.text;
                    Debug.Log(response);
                    response.Replace("object", "objectId");
                    CompletionResponse completionResponse = JsonUtility.FromJson<CompletionResponse>(response);
                    callback.Invoke(completionResponse);
                }
            }
            sending = false;
        }

        private void ReceiveCompletion(CompletionResponse completionResponse) {
            responseText = completionResponse.choices[0].text;
            finishReason = completionResponse.choices[0].finish_reason;
            spentTokens = completionResponse.usage.total_tokens;
            spentDollars = spentTokens * GetDollarsPerToken(completionRequest);
            configOpenAI.totalSpentDollars += spentDollars;
            if (withMemory) {
                memoryPrompt += completionResponse.choices[0].text;
            }
            this.completionResponse = completionResponse;
            SaveConfigInfo();
            Repaint();
        }

        #endregion

        #region Image Request methods

        private void SendImageRequest() {
            imageRequest = new ImageRequest();
            imageRequest.prompt = promptImage;
            imageRequest.n = imageNumber;
            imageRequest.size = GetSizeFromImageSizeType(imageSizeType);
            imageRequest.sizeType = imageSizeType;
            imageRequest.apiKey = configOpenAI.apiKey;
            sending = true;
            GetImages(imageRequest, (imageResponse) => ReceiveImages(imageResponse));
        }

        public void GetImages(ImageRequest imageRequest, Action<ImageResponse> callback) {
            EditorCoroutineUtility.StartCoroutine(GetImagesCoroutine(imageRequest, callback), this);
        }

        private IEnumerator GetImagesCoroutine(ImageRequest imageRequest, Action<ImageResponse> callback) {
            string jsonData = JsonUtility.ToJson(imageRequest);
            byte[] postData = Encoding.UTF8.GetBytes(jsonData);

            using (UnityWebRequest www = UnityWebRequest.PostWwwForm(API_URL_Images, "")) {
                www.uploadHandler = new UploadHandlerRaw(postData);
                www.downloadHandler = new DownloadHandlerBuffer();
                www.SetRequestHeader("Content-Type", "application/json");
                www.SetRequestHeader("Authorization", $"Bearer {imageRequest.apiKey}");

                yield return www.SendWebRequest();

                if (www.isNetworkError || www.isHttpError) {
                    Debug.Log(www.error);
                } else {
                    string response = www.downloadHandler.text;
                    Debug.Log(response);
                    ImageResponse imageResponse = JsonUtility.FromJson<ImageResponse>(response);
                    callback.Invoke(imageResponse);
                }
            }
        }

        private void ReceiveImages(ImageResponse imageResponse) {
            imagesUrls.Clear();
            imageResponse.data.ToList().ForEach(imageData => imagesUrls.Add(imageData.url));
            spentDollars = GetDollarsPerImageRequest();
            configOpenAI.totalSpentDollars += spentDollars;
            SaveConfigInfo();
            SaveImages();
            Repaint();
            sending = false;
        }

        private void SaveImages() {
            imagesTextures.Clear();
            int index = 0;
            imagesUrls.ForEach(url => {
                index++;
                EditorCoroutineUtility.StartCoroutine(SaveImage(url, "GeneratedImages/" + CleanFolderName(imageRequest.prompt), index.ToString()), this);
            });
        }


        private IEnumerator SaveImage(string url, string folderName, string name) {
            UnityWebRequest www = UnityWebRequestTexture.GetTexture(url);
            yield return www.SendWebRequest();

            if (www.result != UnityWebRequest.Result.Success) {
                Debug.Log(www.error);
            } else {
                Texture2D texture = ((DownloadHandlerTexture)www.downloadHandler).texture;
                imagesTextures.Add(texture);
                byte[] bytes = texture.EncodeToPNG();
                var dirPath = Path.Combine(Application.dataPath, folderName);
                if (!Directory.Exists(dirPath)) {
                    Directory.CreateDirectory(dirPath);
                }
                string filePath = Path.Combine(dirPath, name + ".png");
                File.WriteAllBytes(filePath, bytes);
                Repaint();
            }
        }

        private string GetSizeFromImageSizeType(SizeType sizeType) {
            switch (sizeType) {
                case SizeType.small:
                    return "256x256";
                case SizeType.medium:
                    return "512x512";
                case SizeType.large:
                    return "1024x1024";
            }
            return null;
        }

        private int GetSizeIntFromImageSizeType(int value) {
            int size = 0;
            switch (value) {
                case 0:
                    size = 256;
                    break;
                case 1:
                    size = 512;
                    break;
                case 2:
                    size = 1024;
                    break;
            }
            return size;
        }

        #endregion

        #region Config Methods

        private void GetConfigInfo() {
            if (configOpenAI == null) {
                configOpenAI = new ConfigOpenAI();
            }
            configOpenAI.apiKey = PlayerPrefs.GetString("OpenAI_API_KEY");
            configOpenAI.totalSpentDollars = PlayerPrefs.GetFloat("OpenAI_TOTAL_SPENT_DOLLARS");
        }

        private void SaveConfigInfo() {
            PlayerPrefs.SetString("OpenAI_API_KEY", configOpenAI.apiKey);
            PlayerPrefs.SetFloat("OpenAI_TOTAL_SPENT_DOLLARS", configOpenAI.totalSpentDollars);
        }

        #endregion

        #region Utils

        public string CleanFolderName(string nombre) {
            char[] invalidChars = System.IO.Path.GetInvalidFileNameChars();
            StringBuilder sb = new StringBuilder(nombre);
            foreach (char c in invalidChars) {
                sb = sb.Replace(c.ToString(), "");
            }
            sb = sb.Replace(".", "");
            return sb.ToString();
        }

        private string GetModelFromType(CompletionRequest completionRequest) {
            switch (completionRequest.modelType) {

                case ModelType.Davinci:
                    return "text-davinci-003";
                    break;
                case ModelType.Curie:
                    return "text-curie-001";
                    break;
                case ModelType.Babbage:
                    return "text-babbage-001";
                    break;
                case ModelType.Ada:
                    return "text-ada-001";
                    break;
                default:
                    throw new ArgumentOutOfRangeException();
            }
            return "";
        }

        private float GetDollarsPerToken(CompletionRequest completionRequest) {
            switch (modelType) {
                case ModelType.Davinci:
                    return DavinciPrice / 1000.0f;
                    break;
                case ModelType.Curie:
                    return CuriePrice / 1000.0f;
                    break;
                case ModelType.Babbage:
                    return BabbagePrice / 1000.0f;
                    break;
                case ModelType.Ada:
                    return AdaPrice / 1000.0f;
                    break;
                default:
                    throw new ArgumentOutOfRangeException();
            }
        }

        private float GetDollarsPerImageRequest() {
            switch (imageRequest.sizeType) {

                case SizeType.small:
                    return 0.016f * imageRequest.n;
                case SizeType.medium:
                    return 0.018f * imageRequest.n;
                case SizeType.large:
                    return 0.020f * imageRequest.n;
            }
            return 0;
        }

        #endregion

    }

    public enum ModelType {
        Davinci,
        Curie,
        Babbage,
        Ada
    }

    [Serializable]
    public class CompletionRequest {
        [System.NonSerialized] public string apiKey;
        [System.NonSerialized] public ModelType modelType;
        public string model;

        public string prompt = "\n";

        //public string suffix = null;
        public int max_tokens = 16;

        public float temperature = 1;
        //public float topP = 1;
        //public int n = 1;
        //public bool steam = false;
        //public bool echo = false;
        //public string stop = null;

        public CompletionRequest() {
            modelType = ModelType.Davinci;
            model = "text-davinci-003";
            model =
                prompt = "\n";
            //suffix = null;
            max_tokens = 16;
            temperature = 1;
            //topP = 1;
            //n = 1;
            //steam = false; 
            //echo = false;
            //stop = null;
        }

        public CompletionRequest(ModelType modelType, string model, string prompt, string suffix, int maxTokens, float temperature, float topP, int n,
            bool steam, bool echo, string stop) {
            this.modelType = this.modelType;
            this.model = model;
            this.prompt = prompt;
            //this.suffix = suffix;
            this.max_tokens = maxTokens;
            this.temperature = temperature;
            //this.topP = topP;
            //this.n = n;
            //this.steam = steam;
            //this.echo = echo;
            //this.stop = stop;
        }
    }

    [Serializable]
    public class CompletionResponse {
        public string id;

        public string objectId;

        public int created;
        public string model;

        public CompletionResponseChoice[] choices;

        public CompletionResponseUsage usage;

        public override string ToString() {
            return "ID: " + id + "\n object: " + objectId + "\n created: " + created + "\n model: " + model + "\n choices: \n" + choices[0].text +
                   "\n finish_reason: " + choices[0].finish_reason;
        }
    }

    [Serializable]
    public class CompletionResponseChoice {
        public string text;

        public int index;

        //public int logprobs;
        public string finish_reason;
    }

    [Serializable]
    public class CompletionResponseUsage {
        public int prompt_tokens;
        public int completion_tokens;
        public int total_tokens;
    }

    [Serializable]
    public class ConfigOpenAI {
        public string apiKey;
        public float totalSpentDollars;
    }

    public enum SizeType {
        small,
        medium,
        large
    }

    [Serializable]
    public class ImageRequest {
        public string prompt;
        public int n;
        [System.NonSerialized] public SizeType sizeType;
        public string size;
        [System.NonSerialized] public string apiKey;
    }

    [Serializable]
    public class ImageResponse {
        public int created;
        public ImageData[] data;
    }

    [Serializable]
    public class ImageData {
        public string url;
    }
}