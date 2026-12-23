namespace Document.Repository.Services
{
    public class FileService : IFileService
    {
        private readonly FileStorage _storage;
        private readonly ILogger<FileService> _logger;

        // Maximum file size: 10MB for images, 50MB for PDFs
        private const long MaxImageSize = 10 * 1024 * 1024;
        private const long MaxDocumentSize = 50 * 1024 * 1024;

        private static readonly Dictionary<string, byte[]> _fileSignatures = new()
        {
            { ".jpg", [0xFF, 0xD8, 0xFF] },
            { ".jpeg", [0xFF, 0xD8, 0xFF] },
            { ".png", [0x89, 0x50, 0x4E, 0x47] },
            { ".pdf", [0x25, 0x50, 0x44, 0x46] }
        };

        public FileService(FileStorage storage, ILogger<FileService> logger)
        {
            _storage = storage;
            _logger = logger;
        }

        public async Task<string> SaveFileAsync(IFormFile file, string folderName, string[] allowedExtensions)
        {
            if (file == null || file.Length == 0)
            {
                throw new ArgumentException("File is not valid.");
            }

            string fileExtension = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (!allowedExtensions.Contains(fileExtension))
            {
                throw new ArgumentException("Invalid file type. Allowed extensions are: " + string.Join(", ", allowedExtensions));
            }

            long maxSize = fileExtension == ".pdf" ? MaxDocumentSize : MaxImageSize;
            if (file.Length > maxSize)
            {
                throw new ArgumentException($"File size exceeds maximum allowed size of {maxSize / (1024 * 1024)}MB.");
            }

            // Validate file signature (magic bytes)
            if (!await IsValidFileSignatureAsync(file, fileExtension))
            {
                _logger.LogWarning("File upload rejected: Invalid file signature for {Extension}", fileExtension);
                throw new ArgumentException("File content does not match its extension.");
            }

            // The stored name is generated, so nothing from the client reaches the path.
            string relativePath = $"{folderName}/{Guid.NewGuid()}{fileExtension}";
            string fullPath = _storage.Resolve(relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

            using (var fileStream = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await file.CopyToAsync(fileStream);
            }

            _logger.LogInformation("File uploaded successfully: {FilePath}", relativePath);
            return relativePath;
        }

        private static async Task<bool> IsValidFileSignatureAsync(IFormFile file, string extension)
        {
            if (!_fileSignatures.TryGetValue(extension, out var signature))
            {
                return false;
            }

            var header = new byte[signature.Length];
            await using var stream = file.OpenReadStream();
            var read = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false);
            return read == signature.Length && header.SequenceEqual(signature);
        }

        public void DeleteFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                return;
            }

            string fullPath = _storage.Resolve(filePath);
            if (File.Exists(fullPath))
            {
                File.Delete(fullPath);
            }
        }

        public void TryDeleteFiles(params string?[] filePaths)
        {
            foreach (var filePath in filePaths)
            {
                if (string.IsNullOrWhiteSpace(filePath))
                {
                    continue;
                }

                try
                {
                    DeleteFile(filePath);
                }
                catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
                {
                    _logger.LogWarning(ex, "Could not delete stored file {FilePath}.", filePath);
                }
            }
        }
    }
}
