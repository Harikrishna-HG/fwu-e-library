namespace Document.Repository.Services
{
    public interface IFileService
    {
        public Task<string> SaveFileAsync(IFormFile file, string folderName, string[] allowedExtensions);
        public void DeleteFile(string filePath);

        /// <summary>
        /// Deletes files that are no longer referenced. Failures are logged, not thrown: the
        /// database change has already been saved, so a leftover file must not fail the request.
        /// </summary>
        public void TryDeleteFiles(params string?[] filePaths);
    }
}
