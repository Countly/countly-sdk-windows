using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CountlySDK.CountlyCommon.Helpers
{
    abstract internal class StorageBase
    {
        protected object locker = new Object();

        /// <summary>
        /// Saves object into file
        /// </summary>
        /// <typeparam name="T">Object type</typeparam>
        /// <param name="filename">File to save to</param>
        /// <param name="objForSave">Object to save</param>
        /// <returns>True if success, otherwise - False</returns>
        public abstract Task<bool> SaveToFile<T>(string filename, object objForSave) where T : class;

        /// <summary>
        /// Load object from file. Lists and queues load with <see cref="LoadListFromFile{T}"/> and
        /// <see cref="LoadQueueFromFile{T}"/>, which also work in a Native AOT application.
        /// </summary>
        /// <typeparam name="T">Object type</typeparam>
        /// <param name="filename">Filename to load from</param>
        /// <returns>Object from file</returns>
        public abstract Task<T> LoadFromFile<T>(string filename) where T : class;

        /// <summary>
        /// Loads a list saved with <see cref="SaveToFile{T}"/>
        /// </summary>
        /// <typeparam name="T">Item type</typeparam>
        /// <param name="filename">Filename to load from</param>
        /// <returns>The stored list, or null when there is none or it cannot be read</returns>
        public virtual Task<List<T>> LoadListFromFile<T>(string filename) where T : class
        {
            return LoadFromFile<List<T>>(filename);
        }

        /// <summary>
        /// Loads a queue saved with <see cref="SaveToFile{T}"/>
        /// </summary>
        /// <typeparam name="T">Item type</typeparam>
        /// <param name="filename">Filename to load from</param>
        /// <returns>The stored queue, or null when there is none or it cannot be read</returns>
        public virtual Task<Queue<T>> LoadQueueFromFile<T>(string filename) where T : class
        {
            return LoadFromFile<Queue<T>>(filename);
        }

        /// <summary>
        /// Delete file
        /// </summary>
        /// <param name="filename">Filename to delete</param>
        public abstract Task DeleteFile(string filename);

        /// <summary>
        /// Required for testing
        /// </summary>
        /// <param name="folderName"></param>
        /// <returns></returns>
        internal abstract Task<String> GetFolderPath(String folderName);

        /// <summary>
        /// Retrive storage folder name
        /// </summary>
        public string sdkFolder = "countly";
    }
}
