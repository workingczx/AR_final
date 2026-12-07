using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR;

/// <summary>Dispatches one tracked right-hand pointer to the spatial uGUI panel.</summary>
public sealed class QuestPanelPointer
{
    readonly NavigationPanel panel;
    readonly Camera viewer;
    readonly List<RaycastResult> hits = new List<RaycastResult>();
    readonly PointerEventData data;
    readonly LineRenderer ray;
    GameObject hover, press, drag;
    bool previousTrigger, captured, movingPanel;
    float grabDistance;
    Vector3 grabOffset;

    public QuestPanelPointer(NavigationPanel target, Camera camera)
    {
        panel = target;
        viewer = camera;
        data = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left };
        var line = new GameObject("Navigation controller ray");
        line.transform.SetParent(panel.transform.parent, false);
        ray = line.AddComponent<LineRenderer>();
        ray.useWorldSpace = true;
        ray.positionCount = 2;
        ray.startWidth = .0012f;
        ray.endWidth = .00065f;
        var material = new Material(Resources.Load<Shader>("EndoscopeSurface")) { renderQueue = 3050 };
        material.SetFloat("_Mode", 3);
        material.SetColor("_Color", new Color(.32f,.78f,.87f,.8f));
        ray.sharedMaterial = material;
        ray.enabled = false;
    }

    // True while hovering a control or holding a captured interaction.
    public bool Process(bool trigger)
    {
        var right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        Vector3 origin = default;
        Quaternion rotation = default;
        bool hasPose = right.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) && tracked &&
            right.TryGetFeatureValue(CommonUsages.devicePosition, out origin) &&
            right.TryGetFeatureValue(CommonUsages.deviceRotation, out rotation);
        if (!hasPose || !panel.gameObject.activeInHierarchy)
        {
            Cancel();
            previousTrigger = trigger;
            return false;
        }
        var direction = rotation * Vector3.forward;
        var plane = new Plane(panel.transform.forward, panel.transform.position);
        bool intersects = plane.Raycast(new Ray(origin, direction), out float distance) && distance < 3;
        RaycastResult result = default;
        Vector3 spot = origin + direction * distance;
        if (trigger && movingPanel)
        {
            spot = origin + direction * grabDistance;
            panel.transform.position = spot + grabOffset;
            intersects = true;
        }
        if (intersects)
        {
            Vector2 position = viewer.WorldToScreenPoint(spot, Camera.MonoOrStereoscopicEye.Mono);
            data.delta = position - data.position;
            data.position = position;
            hits.Clear();
            panel.Raycaster.Raycast(data, hits);
            foreach (var hit in hits)
            {
                var control = hit.gameObject.GetComponentInParent<Selectable>();
                if (control != null && control.IsInteractable()) { result = hit; break; }
            }
        }
        data.pointerCurrentRaycast = result;
        SetHover(result.gameObject);
        ray.enabled = intersects && (hover != null || captured);
        if (ray.enabled) { ray.SetPosition(0, origin); ray.SetPosition(1, spot); }

        if (trigger && !previousTrigger && hover != null)
        {
            captured = true;
            movingPanel = panel.IsDragHandle(hover);
            if (movingPanel)
            {
                grabDistance = distance;
                grabOffset = panel.transform.position - spot;
            }
            data.pressPosition = data.position;
            data.pointerPressRaycast = result;
            press = ExecuteEvents.ExecuteHierarchy(hover, data, ExecuteEvents.pointerDownHandler);
            drag = ExecuteEvents.GetEventHandler<IDragHandler>(hover);
            if (drag != null)
            {
                ExecuteEvents.Execute(drag, data, ExecuteEvents.initializePotentialDrag);
                ExecuteEvents.Execute(drag, data, ExecuteEvents.beginDragHandler);
            }
        }
        if (trigger && captured && intersects && drag != null)
            ExecuteEvents.Execute(drag, data, ExecuteEvents.dragHandler);
        if (!trigger && previousTrigger && captured)
        {
            if (press != null)
            {
                ExecuteEvents.Execute(press, data, ExecuteEvents.pointerUpHandler);
                if (ExecuteEvents.GetEventHandler<IPointerClickHandler>(hover) == press)
                    ExecuteEvents.Execute(press, data, ExecuteEvents.pointerClickHandler);
            }
            EndDrag();
        }
        previousTrigger = trigger;
        return hover != null || captured;
    }

    void SetHover(GameObject target)
    {
        if (target == hover) return;
        if (hover != null) ExecuteEvents.ExecuteHierarchy(hover, data, ExecuteEvents.pointerExitHandler);
        hover = target;
        if (hover != null) ExecuteEvents.ExecuteHierarchy(hover, data, ExecuteEvents.pointerEnterHandler);
    }

    void EndDrag()
    {
        if (drag != null) ExecuteEvents.Execute(drag, data, ExecuteEvents.endDragHandler);
        data.pointerPressRaycast = default;
        press = drag = null;
        captured = movingPanel = false;
    }

    // Discard navigation hover/drag without sending a click when fitting uses the controllers.
    public void Suspend(bool triggerHeld)
    {
        if (hover != null || captured || ray.enabled) Cancel();
        previousTrigger = triggerHeld;
    }

    void Cancel()
    {
        if (press != null) ExecuteEvents.Execute(press, data, ExecuteEvents.pointerUpHandler);
        EndDrag();
        SetHover(null);
        ray.enabled = false;
    }
}
