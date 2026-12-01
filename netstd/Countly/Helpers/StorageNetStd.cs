/*
Copyright (c) 2012, 2013, 2014 Countly

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE.
*/

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.IsolatedStorage;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text;
using System.Threading.Tasks;
using CountlySDK.CountlyCommon;
using CountlySDK.CountlyCommon.Helpers;
using static CountlySDK.CountlyCommon.CountlyBase;

namespace CountlySDK.Helpers
{
    internal class StorageNetStd : StorageBase
    {
        internal virtual IsolatedStorageFile isolatedStorage { get { throw new NotImplementedException(); } }

        internal virtual void closeIsolatedStorageStream(IsolatedStorageFileStream file) { throw new NotImplementedException(); }

        internal virtual void closeStreamWriter(StreamWriter stream) { throw new NotImplementedException(); }

        /// <summary>
        /// True where DataContractSerializer cannot read the SDK's collections back, for example in a Native AOT
        /// application. State is then stored as JSON in ".json" files, and an XML file an earlier SDK version
        /// wrote is moved to JSON the first time it is loaded. The XML check only runs where the runtime cannot
        /// generate code, so every other application skips it.
        /// </summary>
        internal bool useJsonStorage = !JsonStorage.IsDynamicCodeSupported() && !JsonStorage.XmlCollectionsRoundTrip();

        /// <summary>
        /// Returns the name the JSON format stores the given SDK file under.
        /// </summary>
        private static string JsonName(string filename)
        {
            return Path.ChangeExtension(filename, ".json");
        }

        /// <summary>
        /// Returns the file name the active format stores the given SDK file under.
        /// </summary>
        private string StorageName(string filename)
        {
            return useJsonStorage ? JsonName(filename) : filename;
        }

        private bool IsFileExists(IsolatedStorageFile store, string fileName)
        {
            UtilityHelper.CountlyLogging("[StorageNetStd] Calling 'IsFileExists', with store");
            if (!store.DirectoryExists(sdkFolder)) {
                return false;
            }

            return store.FileExists(Path.Combine(sdkFolder, fileName));
        }

        public bool IsFileExists(string fileName)
        {
            UtilityHelper.CountlyLogging("[StorageNetStd] Calling 'IsFileExists', without store");
            var store = isolatedStorage;
            return IsFileExists(store, StorageName(fileName));
        }

        public override async Task<bool> SaveToFile<T>(string filename, object objForSave)
        {
            UtilityHelper.CountlyLogging("[StorageNetStd] Calling 'SaveToFile'");
            Debug.Assert(filename != null, "Provided filename can't be null");
            Debug.Assert(objForSave != null, "Provided object can't be null");

            lock (locker) {
                bool success = true;
                try {
                    string json = useJsonStorage && objForSave != null ? JsonStorage.Serialize(objForSave) : null;
                    var store = isolatedStorage;

                    if (!store.DirectoryExists(sdkFolder)) {
                        store.CreateDirectory(sdkFolder);
                    }

                    using (IsolatedStorageFileStream file = store.OpenFile(Path.Combine(sdkFolder, StorageName(filename)), FileMode.Create, FileAccess.Write, FileShare.Read)) {
                        if (file != null && json != null) {
                            using (StreamWriter writer = new StreamWriter(file, new UTF8Encoding(false), 4096, true)) {
                                writer.Write(json);
                            }
                        } else if (file != null && objForSave != null) {
                            DataContractSerializer ser = new DataContractSerializer(objForSave.GetType());
                            ser.WriteObject(file, objForSave);
                        }

                        closeIsolatedStorageStream(file);
                    }
                } catch (Exception ex) {
                    success = false;
                    UtilityHelper.CountlyLogging("[StorageNetStd] SaveToFile, save countly data failed." + ex.ToString(), LogLevel.ERROR);
                    ModuleHealthCheck.Track("e501");
                }
                return success;
            }

        }

        public override async Task<T> LoadFromFile<T>(string filename)
        {
            UtilityHelper.CountlyLogging("[StorageNetStd] Calling 'LoadFromFile'");
            Debug.Assert(filename != null, "Provided filename can't be null");

            if (!useJsonStorage) {
                return LoadXml<T>(filename);
            }

            if (JsonFileExists(filename)) {
                return ReadJson(filename, JsonStorage.Deserialize<T>);
            }

            T legacy = LoadXml<T>(filename);
            MoveToJson(filename, legacy);
            return legacy;
        }

        /// <summary>
        /// Loads a stored list. In the JSON format the items are read one by one, because a Native AOT
        /// runtime cannot construct the generic list type through reflection.
        /// </summary>
        public override async Task<List<T>> LoadListFromFile<T>(string filename)
        {
            if (!useJsonStorage) {
                return await base.LoadListFromFile<T>(filename);
            }

            if (JsonFileExists(filename)) {
                return ReadJson(filename, json => ReadItems<T>(filename, json));
            }

            List<T> legacy = CopyLegacy(filename, () => {
                List<T> stored = LoadXml<List<T>>(filename);
                return stored == null ? null : new List<T>(stored);
            });
            MoveToJson(filename, legacy);
            return legacy;
        }

        /// <summary>
        /// Loads a stored queue. The JSON format stores it as a list.
        /// </summary>
        public override async Task<Queue<T>> LoadQueueFromFile<T>(string filename)
        {
            if (!useJsonStorage) {
                return await base.LoadQueueFromFile<T>(filename);
            }

            if (JsonFileExists(filename)) {
                List<T> items = ReadJson(filename, json => ReadItems<T>(filename, json));
                return items == null ? null : new Queue<T>(items);
            }

            Queue<T> legacy = CopyLegacy(filename, () => {
                Queue<T> stored = LoadXml<Queue<T>>(filename);
                return stored == null ? null : new Queue<T>(stored);
            });
            MoveToJson(filename, legacy);
            return legacy;
        }

        /// <summary>
        /// Reads an SDK file in the XML format. Returns null when it does not exist or cannot be read.
        /// </summary>
        private T LoadXml<T>(string filename) where T : class
        {
            T obj = default(T);

            lock (locker) {
                try {
                    var store = isolatedStorage;

                    if (!IsFileExists(store, filename)) {
                        //if file does not exist, return null
                        return obj;
                    }

                    using (var file = store.OpenFile(Path.Combine(sdkFolder, filename), FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) {
                        if (file != null) {
                            DataContractSerializer ser = new DataContractSerializer(typeof(T));
                            obj = (T)ser.ReadObject(file);
                        } else {
                            obj = default(T);
                        }

                        closeIsolatedStorageStream(file);
                    }
                } catch (Exception ex) {
                    UtilityHelper.CountlyLogging("[StorageNetStd] LoadFromFile, Problem while loading from file. " + ex.ToString(), LogLevel.ERROR);
                    ModuleHealthCheck.Track("e503");
                }
            }

            return obj;
        }

        /// <summary>
        /// Copies a collection read from an XML file of an earlier SDK version into a new collection, so a
        /// partly restored object is never used. Returns null when the copy fails.
        /// </summary>
        private TCollection CopyLegacy<TCollection>(string filename, Func<TCollection> copy) where TCollection : class
        {
            try {
                return copy();
            } catch (Exception ex) {
                UtilityHelper.CountlyLogging("[StorageNetStd] LoadFromFile, could not read the XML file [" + filename + "]. " + ex.ToString(), LogLevel.ERROR);
                ModuleHealthCheck.Track("e503");
                return null;
            }
        }

        /// <summary>
        /// Stores a value loaded from an XML file of an earlier SDK version in the JSON format, then deletes
        /// the XML file. The XML file stays when the JSON file could not be written.
        /// </summary>
        private void MoveToJson(string filename, object value)
        {
            if (value == null) {
                return;
            }

            if (SaveToFile<object>(filename, value).Result) {
                DeleteStoredFile(filename);
            }
        }

        /// <summary>
        /// Returns whether the JSON file of an SDK file exists.
        /// </summary>
        private bool JsonFileExists(string filename)
        {
            try {
                return IsFileExists(isolatedStorage, JsonName(filename));
            } catch (Exception ex) {
                UtilityHelper.CountlyLogging("[StorageNetStd] LoadFromFile, could not check the file [" + filename + "]. " + ex.ToString(), LogLevel.ERROR);
                return false;
            }
        }

        /// <summary>
        /// Reads the items of a stored JSON list, and reports unreadable items once for the file.
        /// </summary>
        private static List<T> ReadItems<T>(string filename, string json)
        {
            List<T> items = JsonStorage.DeserializeItems<T>(json, out int skipped);
            if (skipped > 0) {
                UtilityHelper.CountlyLogging("[StorageNetStd] LoadListFromFile, skipped [" + skipped + "] items of [" + filename + "] that could not be read", LogLevel.ERROR);
                ModuleHealthCheck.Track("e503");
            }
            return items;
        }

        /// <summary>
        /// Reads the JSON file of an SDK file and converts its text. Returns null when the file does not exist,
        /// is empty or cannot be read, and logs a failure like the XML format does.
        /// </summary>
        private T ReadJson<T>(string filename, Func<string, T> convert) where T : class
        {
            lock (locker) {
                try {
                    var store = isolatedStorage;
                    string storedName = JsonName(filename);
                    if (!IsFileExists(store, storedName)) {
                        return null;
                    }

                    string json;
                    using (IsolatedStorageFileStream file = store.OpenFile(Path.Combine(sdkFolder, storedName), FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) {
                        using (StreamReader reader = new StreamReader(file, Encoding.UTF8, false, 4096, true)) {
                            json = reader.ReadToEnd();
                        }
                        closeIsolatedStorageStream(file);
                    }

                    if (string.IsNullOrWhiteSpace(json)) {
                        UtilityHelper.CountlyLogging("[StorageNetStd] LoadFromFile, the file [" + storedName + "] is empty", LogLevel.ERROR);
                        ModuleHealthCheck.Track("e503");
                        return null;
                    }
                    return convert(json);
                } catch (Exception ex) {
                    UtilityHelper.CountlyLogging("[StorageNetStd] LoadFromFile, Problem while loading from file. " + ex.ToString(), LogLevel.ERROR);
                    ModuleHealthCheck.Track("e503");
                    return null;
                }
            }
        }

        /// <summary>
        /// Delete file, in both the XML and the JSON format
        /// </summary>
        /// <param name="filename">Filename to delete</param>
        public override async Task DeleteFile(string filename)
        {
            UtilityHelper.CountlyLogging("[StorageNetStd] Calling 'DeleteFile'");
            try {
                DeleteStoredFile(filename);
                DeleteStoredFile(JsonName(filename));
            } catch (Exception ex) {
                UtilityHelper.CountlyLogging("[StorageNetStd] DeleteFile, Problem while loading from file. " + ex.ToString());
            }
        }

        /// <summary>
        /// Deletes a file of the SDK folder under exactly this name, when it exists.
        /// </summary>
        private void DeleteStoredFile(string storedName)
        {
            var store = isolatedStorage;
            if (IsFileExists(store, storedName)) {
                store.DeleteFile(Path.Combine(sdkFolder, storedName));
            }
        }

        internal override async Task<string> GetFolderPath(string folderName)
        {
            // Create a file in isolated storage.
            IsolatedStorageFile store = isolatedStorage;
            IsolatedStorageFileStream stream = new IsolatedStorageFileStream("test.txt", FileMode.Create, store);
            StreamWriter writer = new StreamWriter(stream);
            writer.WriteLine("Hello");
            closeStreamWriter(writer);
            closeIsolatedStorageStream(stream);



            // Retrieve the actual path of the file using reflection.
            string path = stream.GetType().GetField("m_FullPath", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(stream).ToString();
            return path.Replace("test.txt", folderName);
        }
    }
}
