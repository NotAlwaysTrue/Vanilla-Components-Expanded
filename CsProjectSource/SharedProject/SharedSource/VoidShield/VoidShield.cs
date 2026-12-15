using Barotrauma.Items.Components;
using FarseerPhysics;
using FarseerPhysics.Dynamics;

namespace VCE_VoidShield
{
    public partial class VoidShield : ItemComponent
    {
        private PhysicsBody? collider;
        public float Width { get; set; }
        public float Height { get; set; }
        public float Radius { get; set; }
        public Vector2 Offset { get; set; }

        [InGameEditable, Serialize(false, IsPropertySaveable.Yes, description: "Is the shield active. When active, the shield collider is enabled and the shield sprite is drawn.", alwaysUseInstanceValues: true)]
        public bool ShieldActive { get; set; }

        private Item? capturedRoot;
        private Vector2 localPosition;
        private float localRotation;

        // Physics uses a Y-up rotation. Bodyless items store their angle in screen coordinates.
        private static float RotationOf(Item item) => item.body?.Rotation ?? -item.RotationRad;
        private static Vector2 Rotate(Vector2 value, float angle) => Vector2.Transform(value, Matrix.CreateRotationZ(angle));

        // Barotrauma can reuse the previous contents transform while the root is already moving.
        // Capture the slot after layout, including any intermediate containers and the slot angle.
        internal void CaptureContainerOffset(Item container, float slotDegrees)
        {
            Item root = container.RootContainer ?? container;
            float angle = RotationOf(root);
            capturedRoot = root;
            localPosition = Rotate(Item.SimPosition - root.SimPosition, -angle);
            float slotAngle = MathHelper.ToRadians(slotDegrees) * (root.body?.Dir ?? 1f);
            localRotation = (Item.body?.Rotation ?? (RotationOf(container) + slotAngle)) - angle;
            SyncCollider();
        }

        private Item Anchor => capturedRoot != null && capturedRoot == Item.RootContainer && !capturedRoot.Removed
            ? capturedRoot : Item;

        // Both sides use display units here. Only the origin and angle are interpolated for drawing.
        private (Vector2 Position, float Angle) ShieldPose(Item anchor, Vector2 origin, float angle)
        {
            if (anchor != Item)
            {
                origin += ConvertUnits.ToDisplayUnits(Rotate(localPosition, angle));
                angle += localRotation;
            }
            return (origin + Rotate(Offset, angle), angle);
        }

        public VoidShield(Item item, ContentXElement element) : base(item, element)
        {
            Width = element.GetAttributeFloat("width", 0f);
            Height = element.GetAttributeFloat("height", 0f);
            Radius = element.GetAttributeFloat("radius", 0f);
            Offset = element.GetAttributeVector2("offset", Vector2.Zero);
            ShieldActive = element.GetAttributeBool("shieldactive", false);

            InitProjSpecific(element);
            CreateCollider();
        }

        partial void InitProjSpecific(ContentXElement element);

        public override bool UpdateWhenInactive => true;

        public override void Update(float deltaTime, Camera cam) => SyncCollider();

        public override void Move(Vector2 amount, bool ignoreContacts = false) => SyncCollider();

        public override void UpdateBroken(float deltaTime, Camera cam) => SyncCollider();

        private void CreateCollider()
        {
            if (collider != null) { return; }

            bool circle = Radius > 0 && float.IsFinite(Radius);
            if (!circle && (!(Width > 0 && Height > 0) || !float.IsFinite(Width) || !float.IsFinite(Height))) { return; }
            float simWidth = circle ? 0f : ConvertUnits.ToSimUnits(Width);
            float simHeight = circle ? 0f : ConvertUnits.ToSimUnits(Height);
            float simRadius = circle ? ConvertUnits.ToSimUnits(Radius) : 0f;

            collider = new PhysicsBody(simWidth, simHeight, simRadius, 1f,
                // Ray casts ignore fixtures with an empty mask. Keep physical contacts out of this query-only body.
                BodyType.Dynamic, Physics.CollisionProjectile, Category.Cat31)
            {
                Enabled = ShieldActive,
                UserData = this
            };
            collider.FarseerBody.IgnoreGravity = true;
            collider.FarseerBody.FixedRotation = true;
            SyncCollider();
        }

        private void SyncCollider()
        {
            // RemoveItem clears the inventory before Drop clears Container and RootContainer.
            if (Item.ParentInventory == null || capturedRoot != Item.RootContainer) { capturedRoot = null; }
            if (collider == null) { return; }

            var anchor = Anchor;
            collider.Submarine = anchor.Submarine;
            if (collider.Enabled != ShieldActive) { collider.Enabled = ShieldActive; }
            if (!ShieldActive) { return; }

            var pose = ShieldPose(anchor, ConvertUnits.ToDisplayUnits(anchor.SimPosition), RotationOf(anchor));
            collider.SetTransformIgnoreContacts(ConvertUnits.ToSimUnits(pose.Position), pose.Angle);
        }

        public override void RemoveComponentSpecific()
        {
            base.RemoveComponentSpecific();
            if (collider == null) { return; }
            collider.Remove();
            collider = null;
        }
    }
}