namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// FBX를 불러온 결과를 전달하는 DTO임.
    /// </summary>
    public class FBXConversionResult
    {
        public bool IsSuccess { get; }
        public bool Success => IsSuccess;
        public string OutputBaseName { get; }
        public string ErrorMessage { get; }

        private FBXConversionResult(bool success, string outputBaseName, string errorMessage)
        {
            IsSuccess = success;
            OutputBaseName = outputBaseName ?? string.Empty;
            ErrorMessage = errorMessage ?? string.Empty;
        }

        public static FBXConversionResult Succeed(string outputBaseName)
            => new FBXConversionResult(true, outputBaseName, string.Empty);

        public static FBXConversionResult Fail(string errorMessage)
            => new FBXConversionResult(false, string.Empty, errorMessage);
    }
}
