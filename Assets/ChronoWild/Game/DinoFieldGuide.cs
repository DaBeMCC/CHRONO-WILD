using System.Collections.Generic;
using ChronoWild.Core;
using ChronoWild.Prototype;
using ChronoWild.Story;
using ChronoWild.Survival;
using ChronoWild.UI;
using ChronoWild.World;
using UnityEngine;
using UnityEngine.UI;

namespace ChronoWild.Game
{
    /// <summary>
    /// Field-guide cards: the first time the player gets a good look at a species, a card shows
    /// what it really was (period, size, diet), one survival tip, and a note where the island's
    /// version differs from the fossils. Checked twice a second, never per frame.
    /// </summary>
    public sealed class DinoFieldGuide : MonoBehaviour
    {
        sealed class Entry
        {
            public string key, name, latin, facts, tip;
        }

        static readonly Entry Dryosaurus = new Entry
        {
            key = "dryosaurus", name = "Dryosaurus", latin = "Dryosaurus altus · Jurásico Superior, hace ~155 millones de años",
            facts = "Herbívoro bípedo de unos 3 m y 90 kg. Corría sobre sus patas traseras y comía helechos y cícadas. Vivía en manadas.",
            tip = "Huye si te oye correr: acércate andando. La lanza es la mejor arma para cazarlo.",
        };
        static readonly Entry Raptor = new Entry
        {
            key = "raptor", name = "Raptor", latin = "Dromaeosauridae · Cretácico",
            facts = "Carnívoro rápido con una garra curva en cada pie. El Velociraptor real medía unos 2 m, pesaba como un pavo grande y tenía plumas: los de la isla son mucho más grandes.",
            tip = "Le asusta el fuego: no entra en la luz de un fogón y una antorcha encendida lo mantiene a distancia. El garrote lo hace retroceder.",
        };
        static readonly Entry TRex = new Entry
        {
            key = "trex", name = "Tyrannosaurus rex", latin = "Tyrannosaurus rex · Cretácico Superior, hace ~67 millones de años",
            facts = "Uno de los mayores carnívoros terrestres: unos 12 m de largo, 4 m de altura a la cadera y 8 toneladas. Su mordisco era el más fuerte conocido en un animal terrestre.",
            tip = "No le asusta el fuego. No intentes pelear: corre esprintando, rompe la línea de visión entre los árboles y aléjate de su territorio.",
        };
        static readonly Entry Pterosaur = new Entry
        {
            key = "pterosaurio", name = "Pterosaurio", latin = "Pterosauria · Triásico a Cretácico",
            facts = "No eran dinosaurios, sino reptiles voladores primos suyos. Sus alas eran una membrana de piel sostenida por un cuarto dedo larguísimo.",
            tip = "Inofensivos para ti: si vuelan en círculos sobre una zona, suele haber agua o una costa cerca.",
        };

        /// <summary>Hides the cards (recording the showcase video).</summary>
        public static bool HiddenForVideo { get; set; }

        const float LookRange = 32f;
        readonly HashSet<string> seen = new HashSet<string>();
        readonly Queue<Entry> pending = new Queue<Entry>();
        Transform player;
        Canvas canvas;
        RectTransform card;
        Text kicker, title, latin, facts, tip;
        float nextCheck, showUntil;

        void Start()
        {
            var run = FindAnyObjectByType<SurvivalRun>();
            player = run != null ? run.transform : null;
            foreach (var e in new[] { Dryosaurus, Raptor, TRex, Pterosaur })
                if (PlayerPrefs.GetInt("cw_ficha_" + e.key, 0) == 1)
                    { seen.Add(e.key); FieldNotes.Mark(e.name); }
            BuildUi();
        }

        void Update()
        {
            bool playing = (GameStateController.Instance == null || GameStateController.Instance.State == GameState.Playing) && !IntroCinematic.Playing;
            if (Time.unscaledTime >= showUntil)
            {
                if (pending.Count > 0 && playing)
                    Show(pending.Dequeue());
                else
                    card.gameObject.SetActive(false);
            }
            canvas.enabled = playing && !HiddenForVideo;
            if (Time.time < nextCheck || player == null || !playing)
                return;
            nextCheck = Time.time + .5f;
            var cam = Camera.main;
            if (cam == null)
                return;
            
                foreach (var d in FindObjectsByType<Dryosaur>())
                    if (!d.IsDead && InView(cam, d.transform.position + Vector3.up * .4f))
                    {
                        FieldNotes.Mark(d.name);
                        if (d.name == "Dryosaurus" && !seen.Contains(Dryosaurus.key)) Discover(Dryosaurus);
                    }
            if (Physics.Raycast(cam.transform.position, cam.transform.forward, out var flora, 16f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                for (var node = flora.transform; node; node = node.parent)
                {
                    string n = node.name.ToLowerInvariant();
                    if (n.Contains("fern") || n.Contains("helecho")) { FieldNotes.Mark("Helecho"); break; }
                    if (n.Contains("ginkgo")) { FieldNotes.Mark("Ginkgo"); break; }
                    if (n.Contains("conifer")) { FieldNotes.Mark("Conífera"); break; }
                }
            if (!seen.Contains(Raptor.key) || !seen.Contains(TRex.key))
                foreach (var r in FindObjectsByType<DinoAI>())
                {
                    bool apex = r.TryGetComponent<ApexPredator>(out _);
                    var entry = apex ? TRex : Raptor;
                    if (!seen.Contains(entry.key) && InView(cam, r.transform.position + Vector3.up * (apex ? 4f : 1f), apex ? 70f : LookRange))
                        Discover(entry);
                }
            if (!seen.Contains(Pterosaur.key))
                foreach (var f in FindObjectsByType<AmbientFlock>())
                    if (f.name.ToLowerInvariant().Contains("ptero")) foreach (Transform flyer in f.transform)
                        if (InView(cam, flyer.position, 60f)) { Discover(Pterosaur); goto done; }
            done:;
        }

        bool InView(Camera cam, Vector3 point, float range = LookRange)
        {
            Vector3 delta = point - cam.transform.position;
            if (delta.sqrMagnitude > range * range)
                return false;
            Vector3 viewport = cam.WorldToViewportPoint(point);
            if (viewport.z <= 0 || viewport.x < .15f || viewport.x > .85f || viewport.y < .1f || viewport.y > .9f)
                return false;
            return !Physics.Linecast(cam.transform.position, point - delta.normalized * 1.5f, out var hit, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                || hit.transform.IsChildOf(player);
        }

        void Discover(Entry e)
        {
            FieldNotes.Mark(e.name);
            seen.Add(e.key);
            PlayerPrefs.SetInt("cw_ficha_" + e.key, 1);
            pending.Enqueue(e);
        }

        void Show(Entry e)
        {
            kicker.text = "NUEVA ESPECIE · FICHA DE CAMPO";
            title.text = e.name;
            latin.text = e.latin;
            facts.text = e.facts;
            tip.text = "Consejo: " + e.tip;
            card.gameObject.SetActive(true);
            showUntil = Time.unscaledTime + 12f;
            SurvivalSounds.Play(Cue.Finish, .2f, pitch: .8f);
        }

        void BuildUi()
        {
            canvas = UiKit.Overlay("Fichas de dinosaurios", 61);
            var root = (RectTransform)canvas.transform;
            card = UiKit.Rect(root, "Ficha", Vector2.zero, new Vector2(440, 236));
            card.anchorMin = card.anchorMax = card.pivot = new Vector2(1, 1);
            card.anchoredPosition = new Vector2(-36, -150);
            var bg = card.gameObject.AddComponent<Image>();
            bg.color = new Color(.09f, .08f, .06f, .86f);
            bg.raycastTarget = false;
            UiKit.Image(card, "Acento", UiKit.Accent, new Vector2(218, 0), new Vector2(4, 236));
            kicker = UiKit.Label(card, "", false, 14, UiKit.Accent, new Vector2(-6, 96), new Vector2(400, 22), TextAnchor.MiddleLeft);
            title = UiKit.Label(card, "", true, 34, UiKit.Text, new Vector2(-6, 66), new Vector2(400, 40), TextAnchor.MiddleLeft);
            latin = UiKit.Label(card, "", false, 14, new Color(1, 1, 1, .55f), new Vector2(-6, 38), new Vector2(400, 20), TextAnchor.MiddleLeft);
            latin.fontStyle = FontStyle.Italic;
            facts = UiKit.Label(card, "", false, 16, UiKit.Muted, new Vector2(-6, -12), new Vector2(400, 76), TextAnchor.UpperLeft);
            tip = UiKit.Label(card, "", false, 15, new Color(.91f, .78f, .55f, .95f), new Vector2(-6, -84), new Vector2(400, 56), TextAnchor.UpperLeft);
            card.gameObject.SetActive(false);
        }
    }
}
