using UnityEngine;

namespace HelloGear
{
    public class Mod
    {
        // The game calls this every time a map starts.
        public static void Main()
        {
            ModAPI.Register(new Modification
            {
                OriginalItem = ModAPI.FindSpawnable("Brick"),
                NameOverride = "Hello Gear",
                DescriptionOverride = "Activate it and it turns. Activate it again and it stops.",
                CategoryOverride = ModAPI.FindCategory("Machinery"),
                ThumbnailOverride = ModAPI.LoadSprite("thumb.png"),
                AfterSpawn = gear =>
                {
                    gear.GetComponent<SpriteRenderer>().sprite = ModAPI.LoadSprite("gear.png");
                    gear.FixColliders();
                    gear.AddComponent<Motor>();
                }
            });
        }
    }

    public class Motor : MonoBehaviour
    {
        public bool On; // public, so that the game keeps it in saved contraptions

        // The game calls this when the player activates the item.
        private void Use(ActivationPropagation activation) { On = !On; }

        private void FixedUpdate()
        {
            if (On) GetComponent<Rigidbody2D>().angularVelocity = 360;
        }
    }
}
