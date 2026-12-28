using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Compass
{
    /// <summary>
    /// Resolves uGUI selection moves using spatial search, masks, and authored preferred targets.
    /// </summary>
    [AddComponentMenu("Compass/Selection Navigator")]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform), typeof(Selectable))]
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public sealed class SelectionNavigator : MonoBehaviour, IMoveHandler
    {
        internal const float DefaultSearchAngleValue = 60f;
        private const float DefaultDiagonalThresholdValue = 0.65f;
        private const float ScoreTieTolerance = 0.0001f;
        private const float MaxConeAngle = 89.9f;
        private const float MaxAlongOverlapRatio = 0.5f;

        // Sideways gaps count 1.5x in the gap distance, so a target in the same row or column
        // beats a slightly closer one off to the side, while the nearest target in a group
        // further away still wins over a better-aligned one behind it.
        private const float AcrossGapWeight = 1.5f;

        // Only a tiebreak: settles candidates at the same gap, such as overlapping layouts,
        // without outweighing a few pixels of real gap difference.
        private const float CenterDistanceWeight = 0.001f;

        private static readonly List<SelectionNavigator> activeNavigators = new();
        private static readonly ReadOnlyCollection<SelectionNavigator> readOnlyActiveNavigators =
            activeNavigators.AsReadOnly();

        [Header("Navigation")]
        [SerializeField]
        [Tooltip("Only navigators with at least one overlapping group can select each other.")]
        private NavigationMask navigationMask = 1;

        [SerializeField]
        [Tooltip(
            "Directions handled by this navigator. Cardinal directions are enabled by default."
        )]
        private SelectionNavigationDirection allowedDirections =
            SelectionNavigationDirection.Cardinal;

        [SerializeField]
        [Tooltip(
            "Opposite end of the sibling list when nothing is found in these directions. Only applies along a list's long axis."
        )]
        private SelectionNavigationDirection wrapDirections = SelectionNavigationDirection.None;

        [SerializeField]
        [Tooltip("Higher-priority targets win when spatial scores are nearly equal.")]
        private int priority;

        [Header("Search")]
        [SerializeField]
        [Range(0f, 180f)]
        [Tooltip("Maximum angle in degrees from the requested direction for automatic candidates.")]
        private float defaultSearchAngle = DefaultSearchAngleValue;

        [SerializeField]
        [Range(0f, 1f)]
        [Tooltip("Minimum minor-axis ratio required to interpret input as diagonal.")]
        private float diagonalThreshold = DefaultDiagonalThresholdValue;

        [Header("Directions")]
        [SerializeField]
        private SelectionDirectionSettings up = new();

        [SerializeField]
        private SelectionDirectionSettings down = new();

        [SerializeField]
        private SelectionDirectionSettings left = new();

        [SerializeField]
        private SelectionDirectionSettings right = new();

        [SerializeField]
        private SelectionDirectionSettings upLeft = new();

        [SerializeField]
        private SelectionDirectionSettings upRight = new();

        [SerializeField]
        private SelectionDirectionSettings downLeft = new();

        [SerializeField]
        private SelectionDirectionSettings downRight = new();

        private static readonly Vector3[] sharedWorldCorners = new Vector3[4];
        private Selectable selectable;
        private RectTransform rectTransform;
        private Canvas canvas;
        private bool canvasCached;
        private bool warnedNavigationMode;
        private bool warnedMissingEventSystem;

        public NavigationMask NavigationMask
        {
            get => navigationMask;
            set => navigationMask = value;
        }

        public SelectionNavigationDirection AllowedDirections
        {
            get => allowedDirections;
            set => allowedDirections = value & SelectionNavigationDirection.All;
        }

        public SelectionNavigationDirection WrapDirections
        {
            get => wrapDirections;
            set => wrapDirections = value & SelectionNavigationDirection.All;
        }

        public int Priority
        {
            get => priority;
            set => priority = value;
        }

        public float DefaultSearchAngle
        {
            get => defaultSearchAngle;
            set => defaultSearchAngle = Mathf.Clamp(value, 0f, 180f);
        }

        public float DiagonalThreshold
        {
            get => diagonalThreshold;
            set => diagonalThreshold = Mathf.Clamp01(value);
        }

        public Selectable Selectable
        {
            get
            {
                CacheComponents();
                return selectable;
            }
        }

        public static IReadOnlyList<SelectionNavigator> ActiveNavigators =>
            readOnlyActiveNavigators;

        private void Awake()
        {
            CacheComponents();
            EnforceSelectableNavigation(warn: false);
        }

        private void OnEnable()
        {
            CacheComponents();
            EnforceSelectableNavigation(warn: false);
            Register(this);
        }

        private void OnDisable() => Unregister(this);

        private void OnDestroy() => Unregister(this);

        private void OnTransformParentChanged() => CacheCanvas();

        private void Reset()
        {
            navigationMask = 1;
            allowedDirections = SelectionNavigationDirection.Cardinal;
            wrapDirections = SelectionNavigationDirection.None;
            defaultSearchAngle = DefaultSearchAngleValue;
            diagonalThreshold = DefaultDiagonalThresholdValue;

            CacheComponents();
            EnforceSelectableNavigation(warn: false);
        }

        private void OnValidate()
        {
            allowedDirections &= SelectionNavigationDirection.All;
            wrapDirections &= SelectionNavigationDirection.All;
            defaultSearchAngle = Mathf.Clamp(defaultSearchAngle, 0f, 180f);
            diagonalThreshold = Mathf.Clamp01(diagonalThreshold);

            up.Normalize();
            down.Normalize();
            left.Normalize();
            right.Normalize();
            upLeft.Normalize();
            upRight.Normalize();
            downLeft.Normalize();
            downRight.Normalize();

            CacheComponents();
            EnforceSelectableNavigation(warn: false);
        }

        public void OnMove(AxisEventData eventData)
        {
            if (eventData == null)
                throw new ArgumentNullException(nameof(eventData));

            EnforceSelectableNavigation(warn: true);

            // Text editors own directional input until editing ends.
            if (
                selectable is TMP_InputField tmpInput && tmpInput.isFocused
                || selectable is InputField legacyInput && legacyInput.isFocused
            )
                return;

            if (
                !TryResolveDirection(
                    eventData.moveVector,
                    out SelectionNavigationDirection direction
                )
            )
                return;

            SelectionNavigator target = FindTarget(direction);
            if (target == null)
                return;

            EventSystem eventSystem = ResolveEventSystem(eventData);
            if (eventSystem == null)
            {
                if (!warnedMissingEventSystem)
                {
                    Debug.LogWarning(
                        $"[{nameof(SelectionNavigator)}] '{name}' received a move without an EventSystem. Selection was not changed.",
                        this
                    );
                    warnedMissingEventSystem = true;
                }

                return;
            }

            eventSystem.SetSelectedGameObject(target.gameObject, eventData);
            eventData.Use();
        }

        private static EventSystem ResolveEventSystem(AxisEventData eventData)
        {
            BaseInputModule inputModule = eventData.currentInputModule;
            return inputModule != null ? inputModule.GetComponent<EventSystem>() : null;
        }

        public bool TryResolveDirection(
            Vector2 moveVector,
            out SelectionNavigationDirection direction
        )
        {
            direction = SelectionNavigationDirection.None;
            float absoluteX = Mathf.Abs(moveVector.x);
            float absoluteY = Mathf.Abs(moveVector.y);

            if (absoluteX <= Mathf.Epsilon && absoluteY <= Mathf.Epsilon)
                return false;

            SelectionNavigationDirection horizontal =
                moveVector.x < 0f
                    ? SelectionNavigationDirection.Left
                    : SelectionNavigationDirection.Right;
            SelectionNavigationDirection vertical =
                moveVector.y < 0f
                    ? SelectionNavigationDirection.Down
                    : SelectionNavigationDirection.Up;

            float major = Mathf.Max(absoluteX, absoluteY);
            float minor = Mathf.Min(absoluteX, absoluteY);
            bool diagonalIntent = major > Mathf.Epsilon && minor / major >= diagonalThreshold;

            if (diagonalIntent)
            {
                SelectionNavigationDirection diagonal = CombineDirections(vertical, horizontal);
                if (IsDirectionAllowed(diagonal))
                {
                    direction = diagonal;
                    return true;
                }
            }

            SelectionNavigationDirection primary = absoluteY >= absoluteX ? vertical : horizontal;

            if (IsDirectionAllowed(primary))
            {
                direction = primary;
                return true;
            }

            return false;
        }

        public SelectionNavigator FindTarget(SelectionNavigationDirection direction)
        {
            if (!IsSingleDirection(direction) || !IsDirectionAllowed(direction))
                return null;

            SelectionDirectionSettings settings = GetDirectionSettings(direction);
            SelectionNavigator preferredTarget = FindPreferredTarget(settings);
            if (preferredTarget != null)
                return preferredTarget;

            SelectionNavigator automaticTarget = FindAutomaticTarget(direction);
            if (automaticTarget != null)
                return automaticTarget;

            return FindWrapTarget(direction);
        }

        public bool IsWrapEnabled(SelectionNavigationDirection direction) =>
            (wrapDirections & direction) != SelectionNavigationDirection.None;

        public SelectionDirectionSettings GetDirectionSettings(
            SelectionNavigationDirection direction
        )
        {
            return direction switch
            {
                SelectionNavigationDirection.Up => up,
                SelectionNavigationDirection.Down => down,
                SelectionNavigationDirection.Left => left,
                SelectionNavigationDirection.Right => right,
                SelectionNavigationDirection.UpLeft => upLeft,
                SelectionNavigationDirection.UpRight => upRight,
                SelectionNavigationDirection.DownLeft => downLeft,
                SelectionNavigationDirection.DownRight => downRight,
                _
                    => throw new ArgumentOutOfRangeException(
                        nameof(direction),
                        direction,
                        "Expected one direction."
                    ),
            };
        }

        public void ReplacePreferredTargets(
            SelectionNavigationDirection direction,
            IReadOnlyList<SelectionNavigator> targets
        ) => GetDirectionSettings(direction).ReplacePreferredTargets(targets);

        /// <summary>
        /// Returns the effective search angle for one direction.
        /// </summary>
        public float GetSearchAngle(SelectionNavigationDirection direction)
        {
            SelectionDirectionSettings settings = GetDirectionSettings(direction);
            return settings.OverridesSearchAngle ? settings.SearchAngle : defaultSearchAngle;
        }

        public void SetSearchAngle(SelectionNavigationDirection direction, float angle) =>
            GetDirectionSettings(direction).SetSearchAngle(angle);

        public void ClearSearchAngle(SelectionNavigationDirection direction) =>
            GetDirectionSettings(direction).ClearSearchAngle();

        public bool IsValidTarget(SelectionNavigator target)
        {
            if (target == null || target == this || !target.isActiveAndEnabled)
                return false;

            target.CacheComponents();
            if (!target.gameObject.activeInHierarchy || target.selectable == null)
                return false;

            if (!target.selectable.enabled || !target.selectable.IsInteractable())
                return false;

            return (navigationMask & target.navigationMask) != NavigationMask.Nothing;
        }

        private SelectionNavigator FindAutomaticTarget(SelectionNavigationDirection direction) =>
            FindAutomaticTarget(direction, activeNavigators);

        /// <summary>
        /// Finds the best spatial target from an explicit navigator set.
        /// </summary>
        public SelectionNavigator FindAutomaticTarget(
            SelectionNavigationDirection direction,
            IReadOnlyList<SelectionNavigator> candidates
        ) => FindAutomaticTarget(direction, candidates, IsValidTarget);

        /// <summary>
        /// Finds the best spatial target from an explicit navigator set, using a custom rule for
        /// which candidates can be selected. Editor previews use this to treat hidden menus as open.
        /// </summary>
        public SelectionNavigator FindAutomaticTarget(
            SelectionNavigationDirection direction,
            IReadOnlyList<SelectionNavigator> candidates,
            Predicate<SelectionNavigator> isSelectable
        )
        {
            if (candidates == null)
                throw new ArgumentNullException(nameof(candidates));

            if (isSelectable == null)
                throw new ArgumentNullException(nameof(isSelectable));

            if (!IsSingleDirection(direction) || !IsDirectionAllowed(direction))
                return null;

            SelectionNavigator bestTarget = null;
            float bestScore = float.PositiveInfinity;

            for (int i = 0; i < candidates.Count; i++)
            {
                SelectionNavigator candidate = candidates[i];
                if (!isSelectable(candidate))
                    continue;

                if (!TryScoreAutomaticTarget(direction, candidate, out float score))
                    continue;

                if (IsBetterAutomaticTarget(candidate, score, bestTarget, bestScore))
                {
                    bestTarget = candidate;
                    bestScore = score;
                }
            }

            return bestTarget;
        }

        /// <summary>
        /// Scores where a candidate sits relative to this navigator in one direction, from layout alone.
        /// Lower scores are better. Returns false when the candidate is outside the search cone,
        /// not ahead of this navigator, or fully clipped by a scroll viewport this navigator is not in.
        /// Does not check whether the candidate can currently be selected.
        /// </summary>
        public bool TryScoreAutomaticTarget(
            SelectionNavigationDirection direction,
            SelectionNavigator candidate,
            out float score
        )
        {
            score = float.PositiveInfinity;
            if (candidate == null || candidate == this || !IsSingleDirection(direction))
                return false;

            float searchAngle = GetSearchAngle(direction);
            if (searchAngle <= Mathf.Epsilon)
                return false;

            GetScreenRect(out Vector2 sourceMin, out Vector2 sourceMax);
            if (
                !candidate.TryGetVisibleScreenRect(
                    this,
                    out Vector2 targetMin,
                    out Vector2 targetMax
                )
            )
                return false;

            Vector2 along = GetDirectionVector(direction);
            Vector2 across = new(-along.y, along.x);
            Project(
                sourceMin,
                sourceMax,
                along,
                out float sourceAlongMin,
                out float sourceAlongMax
            );
            Project(
                targetMin,
                targetMax,
                along,
                out float targetAlongMin,
                out float targetAlongMax
            );
            Project(
                sourceMin,
                sourceMax,
                across,
                out float sourceAcrossMin,
                out float sourceAcrossMax
            );
            Project(
                targetMin,
                targetMax,
                across,
                out float targetAcrossMin,
                out float targetAcrossMax
            );

            // The candidate's middle must lie past this navigator's middle in the move direction.
            float sourceAlongCenter = (sourceAlongMin + sourceAlongMax) * 0.5f;
            float targetAlongCenter = (targetAlongMin + targetAlongMax) * 0.5f;
            if (targetAlongCenter <= sourceAlongCenter + ScoreTieTolerance)
                return false;

            // The candidate must lie mostly beyond this navigator. Small overlaps from rotated or
            // tightly packed layouts are fine, but a rect sharing most of this one's span is behind
            // or in front of it (such as a button under an open panel), not its neighbour.
            float alongOverlap = sourceAlongMax - targetAlongMin;
            float smallerAlongExtent = Mathf.Min(
                sourceAlongMax - sourceAlongMin,
                targetAlongMax - targetAlongMin
            );
            if (alongOverlap > smallerAlongExtent * MaxAlongOverlapRatio)
                return false;

            // Edge-to-edge gaps, so large targets are judged by their nearest side and not their centre.
            float alongGap = Mathf.Max(0f, targetAlongMin - sourceAlongMax);
            float acrossGap = Mathf.Max(
                0f,
                Mathf.Max(targetAcrossMin - sourceAcrossMax, sourceAcrossMin - targetAcrossMax)
            );

            // Cone test against the candidate's nearest point: a target beside this one is never "ahead".
            float maxSlope = Mathf.Tan(Mathf.Min(searchAngle, MaxConeAngle) * Mathf.Deg2Rad);
            if (acrossGap > alongGap * maxSlope)
                return false;

            Vector2 sourceCenter = (sourceMin + sourceMax) * 0.5f;
            Vector2 targetCenter = (targetMin + targetMax) * 0.5f;
            float weightedAcrossGap = acrossGap * AcrossGapWeight;
            score =
                Mathf.Sqrt(alongGap * alongGap + weightedAcrossGap * weightedAcrossGap)
                + Vector2.Distance(sourceCenter, targetCenter) * CenterDistanceWeight;
            return true;
        }

        private static void Project(
            Vector2 min,
            Vector2 max,
            Vector2 axis,
            out float low,
            out float high
        )
        {
            float a = Vector2.Dot(min, axis);
            float b = Vector2.Dot(new Vector2(min.x, max.y), axis);
            float c = Vector2.Dot(max, axis);
            float d = Vector2.Dot(new Vector2(max.x, min.y), axis);
            low = Mathf.Min(Mathf.Min(a, b), Mathf.Min(c, d));
            high = Mathf.Max(Mathf.Max(a, b), Mathf.Max(c, d));
        }

        /// <summary>
        /// This navigator's screen rect, cut to every scroll viewport (RectMask2D or Mask) around it
        /// that does not also contain <paramref name="viewer"/>. Entering a scroll view from outside
        /// then lands on what the player can see, while moves inside it can still reach hidden rows.
        /// </summary>
        private bool TryGetVisibleScreenRect(
            SelectionNavigator viewer,
            out Vector2 min,
            out Vector2 max
        )
        {
            GetScreenRect(out min, out max);
            Camera eventCamera = GetEventCamera();

            for (Transform parent = transform.parent; parent != null; parent = parent.parent)
            {
                if (!IsClippingViewport(parent) || viewer.transform.IsChildOf(parent))
                    continue;

                GetScreenRect(
                    (RectTransform)parent,
                    eventCamera,
                    out Vector2 clipMin,
                    out Vector2 clipMax
                );
                min = Vector2.Max(min, clipMin);
                max = Vector2.Min(max, clipMax);
                if (min.x >= max.x || min.y >= max.y)
                    return false;
            }

            return true;
        }

        private static bool IsClippingViewport(Transform candidate)
        {
            if (candidate.TryGetComponent(out RectMask2D rectMask) && rectMask.enabled)
                return true;

            return candidate.TryGetComponent(out Mask mask) && mask.enabled;
        }

        /// <summary>
        /// Finds the wrap target at the opposite end of the sibling list.
        /// Only applies along the sibling list's long axis, so rows wrap
        /// horizontally, columns wrap vertically, and grids do not wrap.
        /// </summary>
        public SelectionNavigator FindWrapTarget(SelectionNavigationDirection direction) =>
            FindWrapTarget(direction, activeNavigators);

        /// <summary>
        /// Finds the wrap target at the opposite end of the sibling list
        /// from an explicit navigator set.
        /// </summary>
        public SelectionNavigator FindWrapTarget(
            SelectionNavigationDirection direction,
            IReadOnlyList<SelectionNavigator> candidates
        ) => FindWrapTarget(direction, candidates, IsValidTarget);

        /// <summary>
        /// Finds the wrap target from an explicit navigator set, using a custom rule for which
        /// candidates can be selected.
        /// </summary>
        public SelectionNavigator FindWrapTarget(
            SelectionNavigationDirection direction,
            IReadOnlyList<SelectionNavigator> candidates,
            Predicate<SelectionNavigator> isSelectable
        )
        {
            if (candidates == null)
                throw new ArgumentNullException(nameof(candidates));

            if (isSelectable == null)
                throw new ArgumentNullException(nameof(isSelectable));

            if (
                !IsSingleDirection(direction)
                || !IsDirectionAllowed(direction)
                || !IsWrapEnabled(direction)
            )
                return null;

            CacheComponents();
            Vector2 directionVector = GetDirectionVector(direction);
            Vector2 crossVector = new Vector2(-directionVector.y, directionVector.x);
            Transform parent = transform.parent;
            GetScreenRect(out Vector2 sourceMin, out Vector2 sourceMax);
            Vector2 ownCenter = (sourceMin + sourceMax) * 0.5f;

            float minAlong = Vector2.Dot(ownCenter, directionVector);
            float maxAlong = minAlong;
            float minCross = Vector2.Dot(ownCenter, crossVector);
            float maxCross = minCross;

            SelectionNavigator bestTarget = null;
            float bestAlong = float.PositiveInfinity;

            for (int i = 0; i < candidates.Count; i++)
            {
                SelectionNavigator candidate = candidates[i];
                if (candidate == null || candidate == this)
                    continue;

                if (candidate.transform.parent != parent)
                    continue;

                candidate.GetScreenRect(out Vector2 targetMin, out Vector2 targetMax);
                Vector2 targetCenter = (targetMin + targetMax) * 0.5f;
                float along = Vector2.Dot(targetCenter, directionVector);
                float cross = Vector2.Dot(targetCenter, crossVector);
                minAlong = Mathf.Min(minAlong, along);
                maxAlong = Mathf.Max(maxAlong, along);
                minCross = Mathf.Min(minCross, cross);
                maxCross = Mathf.Max(maxCross, cross);

                if (!isSelectable(candidate))
                    continue;

                if (along < bestAlong)
                {
                    bestTarget = candidate;
                    bestAlong = along;
                }
            }

            if (bestTarget == null || maxAlong - minAlong <= maxCross - minCross)
                return null;

            return bestTarget;
        }

        private SelectionNavigator FindPreferredTarget(SelectionDirectionSettings settings)
        {
            List<SelectionNavigator> preferredTargets = settings.GetMutablePreferredTargets();
            for (int i = 0; i < preferredTargets.Count; i++)
            {
                SelectionNavigator candidate = preferredTargets[i];
                if (IsValidTarget(candidate))
                    return candidate;
            }

            return null;
        }

        private static bool IsBetterAutomaticTarget(
            SelectionNavigator candidate,
            float score,
            SelectionNavigator bestTarget,
            float bestScore
        )
        {
            if (bestTarget == null || score < bestScore - ScoreTieTolerance)
                return true;

            return Mathf.Abs(score - bestScore) <= ScoreTieTolerance
                && candidate.priority > bestTarget.priority;
        }

        private void GetScreenRect(out Vector2 min, out Vector2 max)
        {
            CacheComponents();
            GetScreenRect(rectTransform, GetEventCamera(), out min, out max);
        }

        private static void GetScreenRect(
            RectTransform target,
            Camera eventCamera,
            out Vector2 min,
            out Vector2 max
        )
        {
            Vector3[] worldCorners = sharedWorldCorners;
            target.GetWorldCorners(worldCorners);
            min = max = RectTransformUtility.WorldToScreenPoint(eventCamera, worldCorners[0]);

            for (int i = 1; i < worldCorners.Length; i++)
            {
                Vector2 corner = RectTransformUtility.WorldToScreenPoint(
                    eventCamera,
                    worldCorners[i]
                );
                min = Vector2.Min(min, corner);
                max = Vector2.Max(max, corner);
            }
        }

        private Camera GetEventCamera()
        {
            if (canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay)
                return null;

            return canvas.worldCamera;
        }

        private void CacheComponents()
        {
            if (selectable == null)
                TryGetComponent(out selectable);

            if (rectTransform == null)
                TryGetComponent(out rectTransform);

            if (!canvasCached)
                CacheCanvas();
        }

        private void CacheCanvas()
        {
            canvas = GetComponentInParent<Canvas>(true);
            canvasCached = true;
        }

        private void EnforceSelectableNavigation(bool warn)
        {
            if (selectable == null)
                return;

            Navigation navigation = selectable.navigation;
            if (navigation.mode == Navigation.Mode.None)
                return;

            if (warn && !warnedNavigationMode)
            {
                Debug.LogWarning(
                    $"[{nameof(SelectionNavigator)}] '{name}' expected Selectable.navigation.mode to be None but found {navigation.mode}. Compass restored None.",
                    this
                );
                warnedNavigationMode = true;
            }

            navigation.mode = Navigation.Mode.None;
            selectable.navigation = navigation;
        }

        private bool IsDirectionAllowed(SelectionNavigationDirection direction) =>
            (allowedDirections & direction) != 0;

        private static bool IsSingleDirection(SelectionNavigationDirection direction) =>
            direction != SelectionNavigationDirection.None
            && (direction & SelectionNavigationDirection.All) == direction
            && ((int)direction & ((int)direction - 1)) == 0;

        private static SelectionNavigationDirection CombineDirections(
            SelectionNavigationDirection vertical,
            SelectionNavigationDirection horizontal
        )
        {
            if (vertical == SelectionNavigationDirection.Up)
            {
                return horizontal == SelectionNavigationDirection.Left
                    ? SelectionNavigationDirection.UpLeft
                    : SelectionNavigationDirection.UpRight;
            }

            return horizontal == SelectionNavigationDirection.Left
                ? SelectionNavigationDirection.DownLeft
                : SelectionNavigationDirection.DownRight;
        }

        public static Vector2 GetDirectionVector(SelectionNavigationDirection direction)
        {
            return direction switch
            {
                SelectionNavigationDirection.Up => Vector2.up,
                SelectionNavigationDirection.Down => Vector2.down,
                SelectionNavigationDirection.Left => Vector2.left,
                SelectionNavigationDirection.Right => Vector2.right,
                SelectionNavigationDirection.UpLeft => new Vector2(-1f, 1f).normalized,
                SelectionNavigationDirection.UpRight => new Vector2(1f, 1f).normalized,
                SelectionNavigationDirection.DownLeft => new Vector2(-1f, -1f).normalized,
                SelectionNavigationDirection.DownRight => new Vector2(1f, -1f).normalized,
                _ => Vector2.zero,
            };
        }

        private static void Register(SelectionNavigator navigator)
        {
            if (navigator != null && !activeNavigators.Contains(navigator))
                activeNavigators.Add(navigator);
        }

        private static void Unregister(SelectionNavigator navigator)
        {
            if (navigator != null)
                activeNavigators.Remove(navigator);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetRegistry() => activeNavigators.Clear();
    }
}
