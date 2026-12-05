using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace ChronoWild.Survival
{
    internal static class FieldNotes
    {
        internal static readonly List<string> Entries = new List<string>(
            PlayerPrefs.GetString("cw_phone_fieldnotes", "").Split(new[]{'\n'}, StringSplitOptions.RemoveEmptyEntries));
        internal static void Mark(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || Entries.Contains(name)) return;
            Entries.Add(name);
            PlayerPrefs.SetString("cw_phone_fieldnotes", string.Join("\n", Entries));
        }
    }

    internal sealed partial class SurvivalHUD
    {
        RectTransform appPanel;
        Text appTitle, appBody, navigation;
        RawImage photoView;
        Texture2D photoTexture;
        RectTransform viewfinder;
        RawImage liveView;
        RenderTexture cameraPreview;
        float nextFrame, phoneAngle;
        Text shutterHint;
        float shutterTime = -10f;

        void UpdatePhonePose()
        {
            bool shooting = app == 3 && detailsOpen;
            phoneAngle = Mathf.MoveTowards(phoneAngle,shooting ? 90f : 0f,Time.unscaledDeltaTime * 440f);
            var shell = (RectTransform)details.transform;
            float scale = Mathf.Clamp(Mathf.Min((dashboard.rect.height - 105f) / shell.rect.height,
                (dashboard.rect.width - 48f) / shell.rect.height), .1f, 1.08f);
            shell.localScale = Vector3.one * scale;
            shell.localRotation = Quaternion.Euler(0,0,-phoneAngle);
            shell.anchoredPosition = new Vector2(42, Mathf.Lerp(91,99,details.alpha)
                + scale * shell.rect.width * Mathf.Sin(phoneAngle * Mathf.Deg2Rad));
            if (!shooting || Time.unscaledTime < nextFrame) return;
            nextFrame = Time.unscaledTime + .12f;
            var cam = Camera.main;
            if (!cam) return;
            if (!cameraPreview)
            {
                cameraPreview = new RenderTexture(640,360,24);
                liveView.texture = cameraPreview;
            }
            var target = cam.targetTexture;
            var active = RenderTexture.active;
            try { cam.targetTexture = cameraPreview; cam.Render(); }
            finally { cam.targetTexture = target; RenderTexture.active = active; }
            shutterHint.text = Time.unscaledTime - shutterTime < 1f ? "Foto guardada" : "Enter · Foto     Retroceso · Volver";
        }
        int app = -1, item, selectedApp;
        RectTransform launcher, lockScreen;
        bool locked = true;
        Text notification, infoValue, infoDetail;
        RectTransform infoSheet;
        Image infoIcon;
        Text phoneClock, statusClock, phoneDay;
        Image focusRing;
        float launchTime;
        Image[] tiles = new Image[16];
        static readonly Color[] TileColors = {
            new Color(.52f,.17f,.22f), new Color(.13f,.37f,.29f),
            new Color(.51f,.32f,.13f), new Color(.22f,.28f,.39f), new Color(.22f,.27f,.34f), new Color(.79f,.38f,.14f), new Color(.23f,.43f,.66f), new Color(.47f,.30f,.53f),
            new Color32(46,135,89,255), new Color32(53,113,143,255), new Color32(49,95,169,255), new Color32(52,127,96,255),
            new Color32(125,72,48,255), new Color32(67,120,149,255), new Color32(156,61,88,255), new Color32(81,92,116,255)
        };
        string[] photos = Array.Empty<string>();
        static string PhotoDirectory => Path.Combine(Application.persistentDataPath, "Fotos");
        static readonly string[] Apps = { "Estado", "Hallazgos", "Fabricación", "Cámara", "Reloj", "Objetivo", "Álbum", "Jornada",
            "Mensajes", "Mapas", "Correo", "Llamadas", "Radio", "Tiempo", "Música", "Archivos" };
        static readonly string[] OfflineMessages = {
            "Borradores · 1\n\n«Cuando veas esto, ya habré llegado al campamento».\n\nPendiente de envío.",
            "Mapas sin conexión\n\nIsla · descarga interrumpida al 12 %.",
            "Bandeja de salida\n\nInforme de campo\nAyer · Pendiente de envío",
            "Recientes\n\nBase de expedición\nTres llamadas sin respuesta.",
            "Frecuencias guardadas\n\nCampamento · Sin señal",
            "Último pronóstico\n\nLluvia al anochecer.\nActualización pendiente.",
            "Biblioteca vacía\n\nLas canciones de este dispositivo estaban en la nube.",
            "Recuperación local\n\nBitácora final · Archivo dañado"
        };
        static readonly int[] HomeOrder = {0,1,2,3,8,9,10,11,12,13,14,15,4,5,6,7};

        static Sprite shellSprite;
        static void RoundPhone(Image image)
        {
            if (!shellSprite)
            {
                var texture = new Texture2D(64,64,TextureFormat.RGBA32,false);
                texture.wrapMode = TextureWrapMode.Clamp;
                for (int y=0;y<64;y++)
                    for (int x=0;x<64;x++)
                    {
                        float dx = Mathf.Max(0, Mathf.Abs(x-31.5f)-15.5f);
                        float dy = Mathf.Max(0, Mathf.Abs(y-31.5f)-15.5f);
                        texture.SetPixel(x,y,new Color(1,1,1,Mathf.Clamp01(16.5f-Mathf.Sqrt(dx*dx+dy*dy))));
                    }
                texture.Apply();
                shellSprite = Sprite.Create(texture,new Rect(0,0,64,64),new Vector2(.5f,.5f),100,0,SpriteMeshType.FullRect,new Vector4(18,18,18,18));
            }
            image.sprite = shellSprite;
            image.type = Image.Type.Sliced;
        }

        void BuildPhonePages(RectTransform frame)
        {
            var phoneCanvas = frame.gameObject.AddComponent<Canvas>();
            phoneCanvas.overrideSorting = true;
            phoneCanvas.sortingOrder = 120;
            RoundPhone(frame.GetComponent<Image>());
            frame.GetComponent<Image>().pixelsPerUnitMultiplier = .52f;
            RoundPhone(frame.Find("Pantalla").GetComponent<Image>());
            frame.Find("Pantalla").GetComponent<Image>().pixelsPerUnitMultiplier = .52f;
            Background(Rect(frame,"Botón lateral",181,134,4,47),Ink,false);
            Background(Rect(frame,"Volumen",-181,103,4,64),Ink,false);
            appPanel = Rect(frame,"Aplicación",0,0,350,666);
            RoundPhone(Background(appPanel,new Color32(23,27,32,255),false));
            appTitle = Label(appPanel,"",0,267,290,48,32,Color.white);
            appTitle.fontStyle = FontStyle.Bold;
            RoundPhone(Background(Rect(appPanel,"Contenido",0,-10,314,350),new Color32(36,41,48,255),false));
            appBody = Label(appPanel,"",0,-12,278,300,19,Foreground,TextAnchor.UpperLeft);
            photoView = Graphic(Rect(appPanel,"Fotografía",0,14,278,156));
            infoSheet = Rect(appPanel,"Ficha de información",0,-4,334,470);
            RoundPhone(Background(infoSheet,new Color32(23,27,32,255),false));
            infoIcon = Background(Rect(infoSheet,"Insignia",0,156,68,68),TileColors[4],false);
            RoundPhone(infoIcon);
            var symbol = Graphic(Rect(infoIcon.rectTransform,"Símbolo",0,0,44,44));
            symbol.texture = Resources.Load<Texture2D>("Telefono/Reloj");
            infoValue = Label(infoSheet,"",0,65,300,88,40,Color.white,TextAnchor.MiddleCenter);
            var row = Rect(infoSheet,"Detalle",0,-83,306,155);
            RoundPhone(Background(row,new Color32(45,47,56,255),false));
            infoDetail = Label(row,"",0,0,273,130,19,Foreground);
            launcher = Rect(frame,"Inicio",0,0,350,754);
            RoundPhone(Background(launcher,Color.white,false));
            launcher.GetComponent<Image>().pixelsPerUnitMultiplier = .52f;
            launcher.gameObject.AddComponent<Mask>().showMaskGraphic = false;
            var wallpaper = Graphic(Rect(launcher,"Fondo de pantalla",0,0,350,754));
            wallpaper.texture = Resources.Load<Texture2D>("Telefono/Anochecer");
            wallpaper.uvRect = new Rect(0,0,1,1);
            RoundPhone(Background(Rect(launcher,"Dock",0,-274,332,96),new Color32(51,50,51,225),false));
            focusRing = Background(Rect(launcher,"Selección",0,0,62,62),Color.white,false);
            RoundPhone(focusRing);
            string[] icons = { "Estado","Hallazgos","Fabricacion","Camara","Reloj","Objetivo","Album","Jornada","Mensajes","Mapas","Correo","Llamadas","Radio","Tiempo","Musica","Archivos" };
            for (int i=0;i<Apps.Length;i++)
            {
                int x = -117 + 78*(i%4);
                int y = i < 4 ? 270 : i < 8 ? -264 : i < 12 ? 168 : 66;
                tiles[i] = Background(Rect(launcher,Apps[i],x,y,55,55),TileColors[i],false);
                RoundPhone(tiles[i]);
                Graphic(Rect(launcher,icons[i],x,y,39,39)).texture = Resources.Load<Texture2D>("Telefono/"+icons[i]);
                AddShadow(Label(launcher,i == 2 ? "Recetas" : Apps[i],x,y-39,78,22,14,Color.white,TextAnchor.MiddleCenter));
            }
            lockScreen = Rect(frame,"Bloqueo",0,0,350,754);
            RoundPhone(Background(lockScreen,Color.white,false));
            lockScreen.GetComponent<Image>().pixelsPerUnitMultiplier = .52f;
            lockScreen.gameObject.AddComponent<Mask>().showMaskGraphic = false;
            Graphic(Rect(lockScreen,"Fondo",0,0,350,754)).texture = wallpaper.texture;
            phoneDay = Label(lockScreen,"",0,263,320,32,19,Color.white,TextAnchor.MiddleCenter);
            phoneClock = Label(lockScreen,"",0,203,333,108,78,Color.white,TextAnchor.MiddleCenter);
            phoneClock.fontStyle = FontStyle.Bold;
            Label(lockScreen,"Notificaciones",0,113,300,25,16,Foreground);
            var alert = Rect(lockScreen,"Alerta de expedición",0,60,318,72);
            RoundPhone(Background(alert,new Color32(56,51,64,225),false));
            Graphic(Rect(alert,"Icono", -126,0,31,31)).texture = Resources.Load<Texture2D>("Telefono/Jornada");
            Label(alert,"Expedición",13,13,225,22,17,Color.white).fontStyle = FontStyle.Bold;
            notification = Label(alert,"",13,-12,225,27,15,Foreground);
            frame.Find("Auricular").SetAsLastSibling();
            RoundPhone(frame.Find("Auricular").GetComponent<Image>());
            statusClock = Label(frame,"", -115,354,64,21,15,Color.white,TextAnchor.MiddleCenter);
            Label(frame,"Sin red",104,354,66,21,14,Color.white,TextAnchor.MiddleCenter);
            navigation = Label(frame,"",0,-336,326,26,14,Color.white,TextAnchor.MiddleCenter);
            viewfinder = Rect(frame,"Visor horizontal",0,0,750,346);
            viewfinder.localRotation = Quaternion.Euler(0,0,90);
            RoundPhone(Background(viewfinder,Color.black,false));
            liveView = Graphic(Rect(viewfinder,"Vista en directo",0,10,540,304));
            shutterHint = Label(viewfinder,"",0,-154,540,26,16,Color.white,TextAnchor.MiddleCenter);
            RefreshPhone();
        }

        void UpdatePhoneKeys()
        {
            var keys = Keyboard.current;
            if (keys == null) return;
            int step = keys.rightArrowKey.wasPressedThisFrame ? 1 : keys.leftArrowKey.wasPressedThisFrame ? -1 : 0;
            if (app > 0)
            {
                float t = Mathf.Clamp01((Time.unscaledTime-launchTime)/.16f);
                appPanel.localScale = Vector3.one * Mathf.SmoothStep(.95f,1f,t);
            }
            var clock = ChronoWild.World.DayNightCycle.Instance;
            statusClock.text = clock ? clock.TimeText : "—";
            if (app < 0)
            {
                phoneClock.text = statusClock.text;
                notification.text = "Impacto en " + countdown.text;
                if (locked)
                {
                    phoneDay.text = clock ? "Día " + clock.day + " de expedición" : "Expedición";
                    if (keys.enterKey.wasPressedThisFrame || keys.upArrowKey.wasPressedThisFrame)
                    {
                        locked = false;
                        RefreshPhone();
                    }
                    return;
                }
                phoneDay.text = clock ? clock.day.ToString() : "";
                if (keys.downArrowKey.wasPressedThisFrame) step = 4;
                if (keys.upArrowKey.wasPressedThisFrame) step = -4;
                if (step != 0) selectedApp = (selectedApp + step + Apps.Length) % Apps.Length;
                if (keys.enterKey.wasPressedThisFrame)
                {
                    launchTime = Time.unscaledTime;
                    app = HomeOrder[selectedApp];
                    item = 0;
                    if (app == 6) ReadAlbum();
                }
                if (step != 0 || app >= 0) RefreshPhone();
                return;
            }
            if (app == 4 || app == 7 || app == 5)
            {
                infoValue.text = app == 4 ? statusClock.text : app == 7 ? "Día " + (clock ? clock.day : 1) : "En curso";
                infoDetail.text = app == 4 ? "Hora local de la isla" : app == 7 ? "Impacto estimado\n" + countdown.text : phoneObjective.text;
            }
            if (keys.backspaceKey.wasPressedThisFrame)
            {
                app = -1;
                RefreshPhone();
                return;
            }
            if (keys.upArrowKey.wasPressedThisFrame || keys.downArrowKey.wasPressedThisFrame)
            {
                item = Mathf.Max(0,item + (keys.downArrowKey.wasPressedThisFrame ? 1 : -1));
                RefreshPhone();
            }
            if (app == 3 && keys.enterKey.wasPressedThisFrame) TakePhoto();
        }

        void ReadAlbum()
        {
            photos = Directory.Exists(PhotoDirectory) ? Directory.GetFiles(PhotoDirectory,"*.jpg") : Array.Empty<string>();
            Array.Sort(photos,StringComparer.Ordinal);
            Array.Reverse(photos);
        }

        void RefreshPhone()
        {
            viewfinder.gameObject.SetActive(app == 3);
            lockScreen.gameObject.SetActive(app < 0 && locked);
            launcher.gameObject.SetActive(app < 0 && !locked);
            appPanel.gameObject.SetActive(app > 0);
            if (app < 0)
            {
                focusRing.rectTransform.anchoredPosition = tiles[HomeOrder[selectedApp]].rectTransform.anchoredPosition;
                navigation.text = locked ? "↑  Desbloquear" : string.Empty;
                return;
            }
            navigation.text = "Retroceso · Inicio";
            photoView.gameObject.SetActive((app == 3 || app == 6) && photos.Length > 0);
            appTitle.text = Apps[app];
            bool info = app == 4 || app == 5 || app == 7;
            infoSheet.gameObject.SetActive(info);
            if (info)
            {
                infoIcon.color = TileColors[app];
                infoIcon.GetComponentInChildren<RawImage>().texture = Resources.Load<Texture2D>("Telefono/"+Apps[app]);
            }
            if (app >= 8)
            {
                string message = OfflineMessages[app - 8];
                int split = message.IndexOf("\n\n",StringComparison.Ordinal);
                appBody.text = "<color=#C3BDD8><b>" + message.Substring(0,split) + "</b></color>\n\n" + message.Substring(split+2);
            }
            if (app == 1)
            {
                var entries = FieldNotes.Entries;
                item = Mathf.Clamp(item,0,Mathf.Max(0,(entries.Count-1)/8));
                string list = "";
                for (int i=item*8;i<Mathf.Min(entries.Count,item*8+8);i++) list += "✓  " + entries[i] + "\n";
                appBody.text = entries.Count==0 ? "Recoge un objeto u observa una especie." : list + "\n↑ ↓   Más hallazgos";
            }
            if (app == 2)
            {
                int tools = SurvivalRun.ToolRecipes.Length;
                item = Mathf.Min(item,tools + SurvivalRun.Recipes.Length - 1);
                if (item < tools)
                {
                    var r = SurvivalRun.ToolRecipes[item];
                    appBody.text = r.Name+"\n\n"+Materials(r.Wood,r.Stone,r.Fiber,0)+(r.Requires != SurvivalRun.Tool.None ? "\nRequiere: "+Array.Find(SurvivalRun.ToolRecipes,t=>t.Tool==r.Requires).Name : "")+"\n\nP · Fabricar";
                }
                else
                {
                    var r = SurvivalRun.Recipes[item-tools];
                    appBody.text = r.Name+"\n\n"+Materials(r.Wood,r.Stone,r.Fiber,r.Logs)+"\n\nB · Colocar plano\nE · Añadir materiales";
                }
                appBody.text += "\n\n↑ ↓   Cambiar receta";
            }
            if (app == 6)
            {
                item = Mathf.Clamp(item,0,Mathf.Max(0,photos.Length-1));
                appBody.text = app == 3 ? "Enter · Fotografiar la vista" : photos.Length == 0 ? "Aún no tienes fotografías." : "Fotografías de la isla";
                if (photos.Length == 0) return;
                appBody.text += $"\n\n\n\n\n\n\n\n\n↑ ↓   Foto {item+1}/{photos.Length}";
                if (photoTexture) Destroy(photoTexture);
                photoTexture = new Texture2D(2,2);
                photoTexture.LoadImage(File.ReadAllBytes(photos[item]));
                photoView.texture = photoTexture;
            }
        }

        static string Materials(int wood,int stone,int fibre,int logs)
        {
            var lines = new List<string>();
            if (wood>0) lines.Add("Madera (ramas)  ×"+wood);
            if (stone>0) lines.Add("Piedra (rocas sueltas)  ×"+stone);
            if (fibre>0) lines.Add("Fibra (helechos)  ×"+fibre);
            if (logs>0) lines.Add("Troncos (tala)  ×"+logs);
            return string.Join("\n",lines);
        }

        void TakePhoto()
        {
            var cam = Camera.main;
            if (!cam) return;
            var rt = RenderTexture.GetTemporary(960,540,24);
            var previous = RenderTexture.active;
            var target = cam.targetTexture;
            var shot = new Texture2D(960,540,TextureFormat.RGB24,false);
            try
            {
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                shot.ReadPixels(new Rect(0,0,960,540),0,0);
                shot.Apply();
                Directory.CreateDirectory(PhotoDirectory);
                File.WriteAllBytes(Path.Combine(PhotoDirectory,DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fffffff")+".jpg"),shot.EncodeToJPG(88));
            }
            catch (IOException) { run.Notify("No se pudo guardar la foto."); return; }
            finally
            {
                cam.targetTexture = target;
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
                Destroy(shot);
            }
            shutterTime = Time.unscaledTime;
        }
    }
}
