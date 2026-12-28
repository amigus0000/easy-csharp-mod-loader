using System;
using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace EasyModLoader
{
    /// <summary>Ties the loader to the life of a map.</summary>
    internal sealed class LoaderBehaviour : MonoBehaviour
    {
        public string Rival; // another loader for C# mods; then this one does nothing
        private bool connected, showVersion, confirmed;
        private float menuSince;

        private void Start()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
            showVersion = true;
            if (Rival != null) return;
            try
            {
                GameBridge.Connect();
                connected = true;
            }
            catch (Exception e) { Log.Error("this version of the game is not supported yet, C# mods will not add anything: " + e); }
            StartCoroutine(Updates.Look());
        }

        private void OnDestroy() => SceneManager.sceneLoaded -= OnSceneLoaded;

        // Unity raises this after Awake and before Start of the scene's objects.
        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            showVersion = true;
            if (Rival != null || !connected) return;
            if (scene.buildIndex < 0) Events.CleanScene(scene, null); // a scene from an asset bundle
            CatalogBehaviour catalog = CatalogBehaviour.Main;
            if (!catalog || catalog.gameObject.scene != scene) return;
            try
            {
                Loader.List.FinishChecking(TimeSpan.FromSeconds(60));
                GameBridge.PrepareMap(catalog, Loader.List.Running);
            }
            catch (Exception e) { Log.Error("could not prepare the map: " + e); }
        }

        private void Update()
        {
            if (connected) GameBridge.StartBackgroundScripts();
            if (showVersion && DialogBoxManager.Main)
            {
                showVersion = false; // once per scene, after the game's own Start has set the text
                ShowVersion();
            }
            if (confirmed || !DialogBoxManager.Main) return;
            // The menu has been there for a moment: this version of the loader works.
            if (menuSince == 0) menuSince = Time.realtimeSinceStartup;
            if (Time.realtimeSinceStartup - menuSince < 3) return;
            confirmed = true;
            Loader.Confirm?.Invoke();
        }

        /// <summary>The main menu shows the game's version in a corner; the loader adds its own there.</summary>
        private void ShowVersion()
        {
            foreach (VersionDisplay display in FindObjectsOfType<VersionDisplay>())
            {
                if (!display.JustShowVersion || !display.Text) continue;
                if (Rival == null) display.Text.text = "Easy C# mod loader " + Info.Version + " / " + display.Text.text;
                else Ui.Tell(Text.Say(Rival + " is installed as well. Two loaders would start every mod twice, so Easy C# Mod Loader stays off. Remove one of them.",
                    "Ещё установлен " + Rival + ". Два загрузчика запускали бы каждый мод дважды, поэтому Easy C# Mod Loader выключен. Удалите один из них."));
                if (Rival == null) Ui.TellAboutCrash();
            }
        }

        private void LateUpdate()
        {
            if (connected) GameBridge.HandleNewObjects();
        }

        public void NextFrame(Action action)
        {
            IEnumerator Later() { yield return null; action(); }
            StartCoroutine(Later());
        }
    }
}
