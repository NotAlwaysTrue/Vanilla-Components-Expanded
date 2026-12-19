using Barotrauma;
using Barotrauma.Items.Components;
using FarseerPhysics;
using FarseerPhysics.Dynamics;
using Microsoft.Xna.Framework;

namespace VCE_APS
{
    public partial class ActiveProtectionSystem : Powered
    {
        private const float DefaultMinSpeed = 0f;
        private const float DefaultMaxSpeed = 50f;
        private static readonly Dictionary<Item, Flight> TrackedFlights = [];

        private sealed class Flight(ItemComponent component)
        {
            public readonly ItemComponent Component = component;
            public readonly HashSet<ActiveProtectionSystem> CheckedBy = [];

            public bool IsAirborne => Component switch
            {
                Projectile projectile => projectile.IsActive && !projectile.IsStuckToTarget,
                Throwable throwable => throwable.midAir,
                _ => false
            };
        }

        private readonly Explosion? explosion;
        private bool isOn;

        [Serialize(100f, IsPropertySaveable.Yes, alwaysUseInstanceValues: true)]
        public float Range { get; set; }

        [Serialize(1f, IsPropertySaveable.Yes, alwaysUseInstanceValues: true)]
        public float Probility { get; set; }

        [Serialize(DefaultMaxSpeed, IsPropertySaveable.Yes, alwaysUseInstanceValues: true)]
        public float MaxSpeed { get; set; }

        [Serialize(DefaultMinSpeed, IsPropertySaveable.Yes, alwaysUseInstanceValues: true)]
        public float MinSpeed { get; set; }

        [Serialize(0f, IsPropertySaveable.Yes, alwaysUseInstanceValues: true)]
        public float MinMass { get; set; }

        [Serialize(10000f, IsPropertySaveable.Yes, alwaysUseInstanceValues: true)]
        public float MaxMass { get; set; }

        [Serialize(0f, IsPropertySaveable.Yes, alwaysUseInstanceValues: true)]
        public float ReduceConditionOnIntercept { get; set; }

        public Vector2 MinSize { get; set; }

        public Vector2 MaxSize { get; set; }

        [Serialize(false, IsPropertySaveable.Yes, alwaysUseInstanceValues: true)]
        public bool UseOnIntercept { get; set; }

        [Serialize(false, IsPropertySaveable.Yes, alwaysUseInstanceValues: true)]
        public bool RemoveOnIntercept { get; set; }

        [Serialize(false, IsPropertySaveable.Yes, alwaysUseInstanceValues: true)]
        public bool FunctionInInventory { get; set; }

        [Editable, Serialize(false, IsPropertySaveable.Yes, description: "Is the device currently on.", alwaysUseInstanceValues: true)]
        public bool IsOn
        {
            get { return isOn; }
            set
            {
                if (isOn == value && IsActive == value) { return; }
                IsActive = isOn = value;
            }
        }

        [Editable, Serialize(true, IsPropertySaveable.Yes, alwaysUseInstanceValues: true)]
        public bool InterceptOnlyApproaching { get; set; }

        [Editable, Serialize(false, IsPropertySaveable.Yes, alwaysUseInstanceValues: true)]
        public bool CreateExplosionsOnIntercept { get; set; }


        public ActiveProtectionSystem(Item item, ContentXElement element)
            : base(item, element)
        {
            IsOn = element.GetAttributeBool("ison", false);
            MaxSpeed = element.GetAttributeFloat("maxspeed", DefaultMaxSpeed);
            MinSpeed = element.GetAttributeFloat("minspeed", DefaultMinSpeed);
            MinSize = element.GetAttributeVector2("minsize", new Vector2(0, 0));
            MaxSize = element.GetAttributeVector2("maxsize", new Vector2(1000, 1000));
            MinMass = element.GetAttributeFloat("minmass", 0);
            MaxMass = element.GetAttributeFloat("maxmass", 100);
            Range = element.GetAttributeFloat("range", 100);
            ReduceConditionOnIntercept = element.GetAttributeFloat("reducedcondition", 0);
            Probility = Math.Clamp(element.GetAttributeFloat("probility", 1), 0f, 1f);
            UseOnIntercept = element.GetAttributeBool("useonintercept", false);
            RemoveOnIntercept = element.GetAttributeBool("removeonintercept", false);
            FunctionInInventory = element.GetAttributeBool("functionininventory", false);
            InterceptOnlyApproaching = element.GetAttributeBool("interceptonlyapproaching", true);
            CreateExplosionsOnIntercept = element.GetAttributeBool("createexplosiononintercept", false);

            foreach (var subElement in element.Elements())
            {
                switch (subElement.Name.ToString().ToLowerInvariant())
                {
                    case "explosion":
                        explosion = new Explosion(subElement, Item.ToString());
                        break;
                }
            }
        }

        internal static void TrackLaunch(ItemComponent component)
        {
            if (component.Item is { Removed: false, IsInRemoveQueue: false } target)
            {
                TrackedFlights[target] = new Flight(component);
            }
        }

        internal static void Untrack(Item item) => TrackedFlights.Remove(item);

        internal static void ClearTrackedFlights() => TrackedFlights.Clear();

        // Snapshot the component that started the flight. An item can be thrown or fired.
        // Defer effects and removal until after enumeration.
        internal static void VisitAirborne(Action<ItemComponent> visit)
        {
            foreach (var (item, flight) in TrackedFlights)
            {
                if (!flight.IsAirborne || item.Removed || item.IsInRemoveQueue || item.IsContained)
                {
                    TrackedFlights.Remove(item);
                    continue;
                }
                if (item.body is { PhysEnabled: true }) { visit(flight.Component); }
            }
        }

        public override void Update(float deltaTime, Camera cam)
        {
            base.Update(deltaTime, cam);
            if (Item.Condition <= 0 || !IsOn || !HasPower || TrackedFlights.Count == 0) { return; }
            if (!FunctionInInventory && Item.IsContained) { return; }

            Entity origin = Item.GetRootInventoryOwner();
            Vector2 originPosition = origin.WorldPosition;
            Vector2 originVelocity = GetWorldVelocity(origin);
            Body? originBody = (origin as Item)?.body?.FarseerBody;
            float minSize = MinSize.Length();
            float maxSize = MaxSize.Length();

            // Target status effects can remove or launch other items during this scan.
            foreach (var (target, flight) in TrackedFlights.ToArray())
            {
                if (!TrackedFlights.TryGetValue(target, out var currentFlight) || currentFlight != flight) { continue; }
                if (target is not { Removed: false, IsContained: false, IsInRemoveQueue: false, body: { PhysEnabled: true } targetBody }
                    || !flight.IsAirborne)
                {
                    Untrack(target);
                    continue;
                }
                if (target == Item || target == origin || flight.CheckedBy.Contains(this)) { continue; }

                Vector2 targetPosition = target.WorldPosition;
                Vector2 displacement = targetPosition - originPosition;
                if (displacement.Length() > Range) { continue; }
                float targetSize = targetBody.GetSize().Length();
                if (targetSize < minSize || targetSize > maxSize) { continue; }
                float speed = targetBody.LinearVelocity.Length();
                if (speed < MinSpeed || speed > MaxSpeed) { continue; }
                if (targetBody.Mass < MinMass || targetBody.Mass > MaxMass) { continue; }
                if (InterceptOnlyApproaching && Vector2.Dot(displacement, GetWorldVelocity(target) - originVelocity) >= 0) { continue; }
                if (!HasClearPath(originPosition, origin.Submarine, originBody, targetPosition, target.Submarine, targetBody.FarseerBody)) { continue; }

                flight.CheckedBy.Add(this);

                Item.Use(deltaTime);

                if (CreateExplosionsOnIntercept)
                {
                    explosion?.Explode(targetPosition, Item);
                }

                if (Rand.GetRNG(Rand.RandSync.ServerAndClient).NextSingle() >= Probility) { continue; }

                if (UseOnIntercept)
                {
                    target.Use(deltaTime);
                }

                if (RemoveOnIntercept)
                {
                    EntitySpawner.Spawner?.AddItemToRemoveQueue(target);
                }

                target.Condition -= ReduceConditionOnIntercept;
            }
        }

        private static Vector2 GetWorldVelocity(Entity entity)
        {
            Vector2 localVelocity = entity switch
            {
                Item { body: { PhysEnabled: true } body } => body.LinearVelocity,
                Character character => character.AnimController.Collider.LinearVelocity,
                _ => Vector2.Zero
            };
            return localVelocity + (entity.Submarine?.Velocity ?? Vector2.Zero);
        }

        private static bool HasClearPath(Vector2 originPosition, Submarine? originSub, Body? originBody,
            Vector2 targetPosition, Submarine? targetSub, Body targetBody)
        {
            Vector2 worldStart = ConvertUnits.ToSimUnits(originPosition);
            Vector2 worldEnd = ConvertUnits.ToSimUnits(targetPosition);

            bool Blocks(Fixture fixture) => fixture.Body != originBody && fixture.Body != targetBody;

            bool ClearInside(Submarine sub)
            {
                // Both endpoints must be transformed into the same submarine's physics space.
                Vector2 offset = sub.SimPosition;
                return Submarine.CheckVisibility(worldStart - offset, worldEnd - offset, ignoreLevel: true,
                    blocksVisibilityPredicate: Blocks) == null;
            }

            if (originSub != null && originSub == targetSub) { return ClearInside(originSub); }

            return Submarine.CheckVisibility(worldStart, worldEnd, blocksVisibilityPredicate: Blocks) == null
                && (originSub == null || ClearInside(originSub))
                && (targetSub == null || ClearInside(targetSub));
        }
    }
}
