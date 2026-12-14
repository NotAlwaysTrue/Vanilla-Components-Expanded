using Barotrauma.Items.Components;
using Microsoft.Xna.Framework.Graphics;

namespace VCE_VoidShield
{
    public partial class VoidShield : IDrawableComponent
    {
        private Sprite? sprite;

        public Vector2 DrawSize => Vector2.Zero;

        public bool AlwaysDraw { get; set; }

        partial void InitProjSpecific(ContentXElement element)
        {
            foreach (ContentXElement subElement in element.Elements())
            {
                string textureDir = GetTextureDirectory(subElement);
                switch (subElement.Name.ToString().ToLowerInvariant())
                {
                    case "sprite":
                        sprite = new Sprite(subElement, path: textureDir);
                        Drawable = true;
                        break;
                }
            }
            AlwaysDraw = element.GetAttributeBool("alwaysdraw", false);
        }

        public void Draw(SpriteBatch spriteBatch, bool editing, float _ = -1, Color? color = null)
        {
            if (Item.Container != null && !AlwaysDraw) { return; }
            DrawSprite(spriteBatch, color);

            if (GameMain.DebugDraw)
            {
                DebugDrawCollider(spriteBatch);
            }
        }
        internal void DebugDrawCollider(SpriteBatch spriteBatch)
        {
            if (collider == null) { return; }
            collider.UpdateDrawPosition(interpolate: false);
            collider.DebugDraw(spriteBatch, ShieldActive ? Color.Lime : Color.Red * 0.75f, forceColor: true);
        }

        internal void DrawSprite(SpriteBatch spriteBatch, Color? color)
        {
            if (sprite == null || !ShieldActive) { return; }

            var anchor = Anchor;
            var pose = anchor.body is { Enabled: true } body
                ? ShieldPose(anchor, body.DrawPosition, body.DrawRotation)
                : ShieldPose(anchor, anchor.DrawPosition, RotationOf(anchor));
            var screenPosition = new Vector2(pose.Position.X, -pose.Position.Y);
            sprite.Draw(spriteBatch, screenPosition, color ?? Color.White, sprite.Origin, -pose.Angle, Item.Scale, SpriteEffects.None, sprite.Depth);
        }

        internal static bool ContainerDrawsItsContents(Item item)
        {
            while (item.Container is { } parent)
            {
                var inventory = item.ParentInventory as ItemInventory;
                var container = inventory?.Container ?? parent.GetComponent<ItemContainer>();
                if (container is { HideItems: true }) { return false; }
                if (parent.Container == null && parent.body is { Enabled: false }) { return false; }
                if (inventory?.Container is { } owner)
                {
                    foreach (var entry in owner.containedItems)
                    {
                        if (entry.Item == item && entry.Hide) { return false; }
                    }
                }
                item = parent;
            }
            return true;
        }
    }
}
