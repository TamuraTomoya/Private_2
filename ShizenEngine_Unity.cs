using System;
using UdonSharp;
using UnityEngine;
using VRC.SDK3.StringLoading;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

// クラス外に enum を配置（ネスト禁止のため）
public enum DownloadMode
{
    None,
    WindStrength,
    WindDirection
}

public class ShizenEngine_Unity : UdonSharpBehaviour
{
    // --- シェーダー更新対象のオブジェクト ---
    public GameObject controlOBJ;
    public GameObject controlOBJ2;
    public GameObject controlOBJ3;
    
    // --- 位置更新対象のオブジェクト ---
    //public Transform Architecture1;
    //public Transform Architecture2;
    
    // --- 回転更新対象のオブジェクト ---
    public Transform rotArchitecture1;
    public Transform rotArchitecture2;
    public Transform rotArchitecture3;

    // --- 表示用（TextMeshPro） ---
    public TMPro.TextMeshPro statusDisplay;
    public TMPro.TextMeshPro windStrengthDisplay;

    // --- シェーダー用各オブジェクトのパラメータ ---
    public float multiplier_OBJ1 = 1.0f;
    public float offset_OBJ1 = 0.0f;
    public float multiplier_OBJ2 = 1.0f;
    public float offset_OBJ2 = 0.0f;
    public float multiplier_OBJ3 = 1.0f;
    public float offset_OBJ3 = 0.0f;

    // --- 位置更新対象の各オブジェクト用パラメータ（風の効果を変更） ---
    public float translationMultiplier_Arch1 = 1.0f;
    public float translationOffset_Arch1 = 0.0f;
    public float translationMultiplier_Arch2 = 1.0f;
    public float translationOffset_Arch2 = 0.0f;

    // --- 回転更新対象の各オブジェクト用パラメータ ---
    public float rotationMultiplier_RotArch1 = 1.0f;
    public float rotationOffset_RotArch1 = 0.0f;
    public float rotationMultiplier_RotArch2 = 1.0f;
    public float rotationOffset_RotArch2 = 0.0f;
    public float rotationMultiplier_RotArch3 = 1.0f;
    public float rotationOffset_RotArch3 = 0.0f;

    // --- 物理シミュレーション用パラメータ ---
    public float windScale = 1.0f;
    public float friction = 0.1f;

    // --- 風データ（ファイルからパース） ---
    private float[] windStrengths;
    private float[] windAngles;  // 0～360（度）の値

    private int currentIndex = 0;  // 現在のデータインデックス

    private bool isRunning = false;
    private bool shouldStop = false;
    private bool isApplyingWind = false;
    private float timeSinceLastUpdate = 0f;
    private float updateInterval = 0.1f;

    // --- ファイルダウンロード用URLリスト ---
    public VRCUrl[] predefinedWindStrengthURLs;
    public VRCUrl[] predefinedWindDirectionURLs;
    private int currentWindStrengthURLIndex = 0;
    private int currentWindDirectionURLIndex = 0;

    // --- ダウンロード中のモード ---
    private DownloadMode currentDownloadMode = DownloadMode.None;

    // --- 初回待機用（Interact後、分変更まで待機） ---
    private bool waitingForMinuteChange = false;
    private int interactMinute = -1;

    // --- 位置更新用：各オブジェクト専用の速度変数 ---
    private Vector3 velocityArch1 = Vector3.zero;
    private Vector3 velocityArch2 = Vector3.zero;

    // --- 回転更新用：各オブジェクト専用の角速度変数 ---
    private Vector3 angularVelocity_RotArch1 = Vector3.zero;
    private Vector3 angularVelocity_RotArch2 = Vector3.zero;
    private Vector3 angularVelocity_RotArch3 = Vector3.zero;

    void Start()
    {
        Debug.Log("System initialized.");
        SetInitialWindStrengthURLBasedOnTime();
        SetInitialWindDirectionURLBasedOnTime();
    }

    // --- 初期URL設定 ---
    private void SetInitialWindStrengthURLBasedOnTime()
    {
        if (predefinedWindStrengthURLs == null || predefinedWindStrengthURLs.Length == 0)
        {
            Debug.LogError("No predefined wind strength URLs set!");
            UpdateStatus("Error: No wind strength URLs set!");
            return;
        }
        System.DateTime currentTime = DateTime.UtcNow.AddHours(9); // JST
        int lastDigitOfMinute = currentTime.Minute % 10;
        lastDigitOfMinute = lastDigitOfMinute - 1;
        currentWindStrengthURLIndex = lastDigitOfMinute % predefinedWindStrengthURLs.Length;
        Debug.Log($"Wind Strength - Current time: {currentTime:HH:mm}, Starting URL index: {currentWindStrengthURLIndex}");
    }

    private void SetInitialWindDirectionURLBasedOnTime()
    {
        if (predefinedWindDirectionURLs == null || predefinedWindDirectionURLs.Length == 0)
        {
            Debug.LogError("No predefined wind direction URLs set!");
            UpdateStatus("Error: No wind direction URLs set!");
            return;
        }
        System.DateTime currentTime = DateTime.UtcNow.AddHours(9);
        int lastDigitOfMinute = currentTime.Minute % 10;
        lastDigitOfMinute = lastDigitOfMinute - 1;
        currentWindDirectionURLIndex = lastDigitOfMinute % predefinedWindDirectionURLs.Length;
        Debug.Log($"Wind Direction - Current time: {currentTime:HH:mm}, Starting URL index: {currentWindDirectionURLIndex}");
    }

    // --- ファイルダウンロード処理 ---
    private void LoadWindStrengthFile()
    {
        if (predefinedWindStrengthURLs == null || predefinedWindStrengthURLs.Length == 0)
        {
            Debug.LogError("No predefined wind strength URLs set!");
            UpdateStatus("Error: No wind strength URLs set!");
            return;
        }
        VRCUrl currentURL = predefinedWindStrengthURLs[currentWindStrengthURLIndex];
        Debug.Log("Starting wind strength file download from URL: " + currentURL.Get());
        UpdateStatus($"Downloading wind strength {currentWindStrengthURLIndex}...");
        currentDownloadMode = DownloadMode.WindStrength;
        VRCStringDownloader.LoadUrl(currentURL, (IUdonEventReceiver)this);
    }

    private void LoadWindDirectionFile()
    {
        if (predefinedWindDirectionURLs == null || predefinedWindDirectionURLs.Length == 0)
        {
            Debug.LogError("No predefined wind direction URLs set!");
            UpdateStatus("Error: No wind direction URLs set!");
            return;
        }
        VRCUrl currentURL = predefinedWindDirectionURLs[currentWindDirectionURLIndex];
        Debug.Log("Starting wind direction file download from URL: " + currentURL.Get());
        UpdateStatus($"Downloading wind direction {currentWindDirectionURLIndex}...");
        currentDownloadMode = DownloadMode.WindDirection;
        VRCStringDownloader.LoadUrl(currentURL, (IUdonEventReceiver)this);
    }

    public override void OnStringLoadError(IVRCStringDownload result)
    {
        Debug.LogError($"Error loading file ({currentDownloadMode}): {result.ErrorCode} - {result.Error}");
        UpdateStatus($"Error: {result.ErrorCode} - {result.Error}");
        if (currentDownloadMode == DownloadMode.WindStrength)
        {
            MoveToNextWindStrengthURL();
            LoadWindStrengthFile();
        }
        else if (currentDownloadMode == DownloadMode.WindDirection)
        {
            MoveToNextWindDirectionURL();
            LoadWindDirectionFile();
        }
    }

    public override void OnStringLoadSuccess(IVRCStringDownload result)
    {
        Debug.Log("File downloaded successfully for mode: " + currentDownloadMode);
        string fileContent = result.Result;
        if (currentDownloadMode == DownloadMode.WindStrength)
        {
            ParseWindStrengthFile(fileContent);
            // 次に風向ファイルをダウンロード
            LoadWindDirectionFile();
        }
        else if (currentDownloadMode == DownloadMode.WindDirection)
        {
            ParseWindDirectionFile(fileContent);
            // 両方のデータ取得後、シミュレーション開始
            if (windStrengths != null && windAngles != null)
            {
                Debug.Log("Starting wind application simulation.");
                isApplyingWind = true;
                currentIndex = 0;
            }
        }
    }

    // --- ファイル内容のパース ---
    private void ParseWindStrengthFile(string fileContent)
    {
        string[] lines = fileContent.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
        windStrengths = new float[lines.Length];
        for (int i = 0; i < lines.Length; i++)
        {
            if (float.TryParse(lines[i], out float value))
            {
                windStrengths[i] = value;
            }
            else
            {
                Debug.LogWarning("Invalid wind strength value in file: " + lines[i]);
            }
        }
        Debug.Log("Wind strength file parsed successfully.");
        UpdateStatus("Wind strength loaded successfully!");
    }

    private void ParseWindDirectionFile(string fileContent)
    {
        string[] lines = fileContent.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
        windAngles = new float[lines.Length];
        for (int i = 0; i < lines.Length; i++)
        {
            if (float.TryParse(lines[i], out float angle))
            {
                windAngles[i] = angle;
            }
            else
            {
                Debug.LogWarning("Invalid wind direction value in file: " + lines[i]);
            }
        }
        Debug.Log("Wind direction file parsed successfully.");
        UpdateStatus("Wind direction loaded successfully!");
    }

    private void UpdateStatus(string message)
    {
        if (statusDisplay != null)
        {
            statusDisplay.text = message;
        }
    }

    // --- URL切替処理 ---
    private void MoveToNextWindStrengthURL()
    {
        currentWindStrengthURLIndex = (currentWindStrengthURLIndex + 1) % predefinedWindStrengthURLs.Length;
        Debug.Log($"Moving to next wind strength URL: Index {currentWindStrengthURLIndex}");
    }

    private void MoveToNextWindDirectionURL()
    {
        currentWindDirectionURLIndex = (currentWindDirectionURLIndex + 1) % predefinedWindDirectionURLs.Length;
        Debug.Log($"Moving to next wind direction URL: Index {currentWindDirectionURLIndex}");
    }

    private void MoveToNextWindFiles()
    {
        MoveToNextWindStrengthURL();
        MoveToNextWindDirectionURL();
        LoadWindStrengthFile();
    }

    private void ResetState()
    {
        windStrengths = null;
        windAngles = null;
        isRunning = false;
        shouldStop = false;
        isApplyingWind = false;
        currentIndex = 0;
        // グローバルおよび各オブジェクト専用の速度・角速度のリセット
        velocityArch1 = Vector3.zero;
        velocityArch2 = Vector3.zero;
        angularVelocity_RotArch1 = Vector3.zero;
        angularVelocity_RotArch2 = Vector3.zero;
        angularVelocity_RotArch3 = Vector3.zero;
        // 初期URLの再設定
        SetInitialWindStrengthURLBasedOnTime();
        SetInitialWindDirectionURLBasedOnTime();
    }

    // --- ユーザー操作（Interact）による開始／停止 ---
    public override void Interact()
    {
        if (isRunning)
        {
            shouldStop = true;
            isRunning = false;
            isApplyingWind = false;
            waitingForMinuteChange = false;
            Debug.Log("Interact: Stopping the process.");
        }
        else
        {
            Debug.Log("Interact: Starting the process. Waiting for minute change before file download.");
            ResetState();
            isRunning = true;
            // 初回ダウンロードのため、JSTの現在分を記録して待機
            waitingForMinuteChange = true;
            interactMinute = DateTime.UtcNow.AddHours(9).Minute;
            UpdateStatus("Waiting for minute change for Syncronizing...");
        }
    }

    void Update()
    {
        // --- 初回ダウンタイム待機処理 ---
        if (waitingForMinuteChange)
        {
            int currentMinute = DateTime.UtcNow.AddHours(9).Minute;
            if (currentMinute != interactMinute)
            {
                waitingForMinuteChange = false;
                Debug.Log("Minute changed. Connection start.");
                LoadWindStrengthFile();
            }
            return; // 待機中はそれ以降の処理をスキップ
        }

        if (!isRunning) return;

        if (isApplyingWind && windStrengths != null && windAngles != null &&
            windStrengths.Length > 0 && windAngles.Length > 0)
        {
            timeSinceLastUpdate += Time.deltaTime;
            if (timeSinceLastUpdate >= updateInterval)
            {
                ApplyWindData();
                timeSinceLastUpdate = 0f;
                if (currentIndex >= windStrengths.Length || currentIndex >= windAngles.Length)
                {
                    Debug.Log("Finished applying wind data.");
                    isApplyingWind = false;
                    MoveToNextWindFiles();
                }
            }
        }
    }

    // --- 風データ適用処理 ---
    private void ApplyWindData()
    {
        // 風速ファイルからの基本風速
        float baseWindStrength = windStrengths[currentIndex];

        // --- シェーダー更新用処理（controlOBJ群） ---
        float appliedWindStrength1 = (baseWindStrength * multiplier_OBJ1) + offset_OBJ1;
        float appliedWindStrength2 = (baseWindStrength * multiplier_OBJ2) + offset_OBJ2;
        float appliedWindStrength3 = (baseWindStrength * multiplier_OBJ3) + offset_OBJ3;

        Material mat = controlOBJ.GetComponent<MeshRenderer>().sharedMaterial;
        Material mat2 = controlOBJ2.GetComponent<MeshRenderer>().sharedMaterial;
        Material mat3 = controlOBJ3.GetComponent<MeshRenderer>().sharedMaterial;

        mat.SetFloat("_GlobalWindStrength", appliedWindStrength1);
        mat2.SetFloat("_GlobalWindStrength", appliedWindStrength2);
        mat3.SetFloat("_GlobalWindStrength", appliedWindStrength3);

        Debug.Log($"Applied wind strength values (shader): OBJ1: {appliedWindStrength1}, OBJ2: {appliedWindStrength2}, OBJ3: {appliedWindStrength3}");
        UpdateWindStrengthDisplay(baseWindStrength);

        // --- 風向きの計算 ---
        float windAngle = windAngles[currentIndex];
        float angleRad = windAngle * Mathf.Deg2Rad;
        Vector3 computedWindDirection = new Vector3(Mathf.Cos(angleRad), 0, Mathf.Sin(angleRad)).normalized;

        // --- 位置更新（Architecture1, Architecture2） ---
        //float effectiveStrength_Arch1 = (baseWindStrength * translationMultiplier_Arch1) + translationOffset_Arch1;
        //float effectiveStrength_Arch2 = (baseWindStrength * translationMultiplier_Arch2) + translationOffset_Arch2;
        //Vector3 windVector_Arch1 = computedWindDirection * effectiveStrength_Arch1 * windScale;
        //Vector3 windVector_Arch2 = computedWindDirection * effectiveStrength_Arch2 * windScale;

        //velocityArch1 += windVector_Arch1 * Time.deltaTime;
        //velocityArch2 += windVector_Arch2 * Time.deltaTime;
        //velocityArch1 *= (1f - friction * Time.deltaTime);
        //velocityArch2 *= (1f - friction * Time.deltaTime);
        //Architecture1.position += velocityArch1 * Time.deltaTime;
        //Architecture2.position += velocityArch2 * Time.deltaTime;

        // --- 回転更新（rotArchitecture1, rotArchitecture2, rotArchitecture3） ---
        float effectiveStrength_RotArch1 = (baseWindStrength * rotationMultiplier_RotArch1) + rotationOffset_RotArch1;
        float effectiveStrength_RotArch2 = (baseWindStrength * rotationMultiplier_RotArch2) + rotationOffset_RotArch2;
        float effectiveStrength_RotArch3 = (baseWindStrength * rotationMultiplier_RotArch3) + rotationOffset_RotArch3;
        Vector3 windTorque_RotArch1 = computedWindDirection * effectiveStrength_RotArch1 * windScale;
        Vector3 windTorque_RotArch2 = computedWindDirection * effectiveStrength_RotArch2 * windScale;
        Vector3 windTorque_RotArch3 = computedWindDirection * effectiveStrength_RotArch3 * windScale;

        angularVelocity_RotArch1 += windTorque_RotArch1 * Time.deltaTime;
        angularVelocity_RotArch2 += windTorque_RotArch2 * Time.deltaTime;
        angularVelocity_RotArch3 += windTorque_RotArch3 * Time.deltaTime;
        angularVelocity_RotArch1 *= (1f - friction * Time.deltaTime);
        angularVelocity_RotArch2 *= (1f - friction * Time.deltaTime);
        angularVelocity_RotArch3 *= (1f - friction * Time.deltaTime);
        rotArchitecture1.Rotate(angularVelocity_RotArch1 * Time.deltaTime, Space.Self);
        rotArchitecture2.Rotate(angularVelocity_RotArch2 * Time.deltaTime, Space.Self);
        rotArchitecture3.Rotate(angularVelocity_RotArch3 * Time.deltaTime, Space.Self);

        currentIndex++;
    }

    private void UpdateWindStrengthDisplay(float currentWindStrength)
    {
        if (windStrengthDisplay != null)
        {
            windStrengthDisplay.text = $"{currentWindStrength:F2}";
        }
    }
}
