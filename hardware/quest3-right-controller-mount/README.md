# Quest 3 right-controller mount

Print **one bracket** to attach the existing **9 mm dummy endoscope grip** to the right Quest 3 Touch Plus controller. The bracket holds the scope alongside the lower controller grip. The tip extends 31 mm beyond the wrist-strap end. The 10 mm collar remains exposed to stop against the guide.

![Assembled mount and four pairs of tie openings](mount-preview.png)

## At the printer

Open [right-controller-mount.stl](right-controller-mount.stl) in PrusaSlicer at **100% in millimetres**. The bed orientation is built into the file. The broad outer face rests on the bed and the displayed dimensions should be **28 × 38 × 34.8 mm**.

The offline PrusaSlicer 2.9.7 test used a 0.4 mm nozzle, 0.20 mm layers, four perimeters, 25% infill and build-plate supports. Select the lab profile for the assigned printer and material. Inspect the support preview, then clear all eight tie openings after printing.

## Parts and assembly

- Two low-profile ties about 200 mm long for the controller and two about 100 mm long for the scope. These are starting lengths for trimming. Choose ties **3.6–4 mm wide and up to 1.5 mm thick**.
- About **1 mm of compressible, nonslip liner** for the controller pads and scope cradle. Keep the tie openings clear.

1. Thread each tie loosely through its pair of openings. The two wide-spaced pairs wrap around the controller. The two narrow-spaced pairs wrap around the scope.
2. Fit the padded wider cradle to the outside of the right grip, opposite the squeeze button. Center the controller bands about 16 mm and 40 mm from the butt. Route the wrist cord clear, with closures away from the buttons and palm.
3. Seat the flat rear of the 9 mm dummy grip against the small cradle’s end stop. Point the tip toward the wrist-strap end. Tighten the two scope ties around the grip, leaving the collar and 1.6 mm shaft free.
4. Make a removable witness mark on the dummy grip and bracket. Gently pull, push and twist the blunt grip. Check the mark stays aligned, the housing stays undistorted, and the controls and wrist strap remain usable.
5. In the headset, try your usual grasp, approach and wrist rotation. Once the mount is secure, calibrate the **physical controller-to-tip offset and shaft direction**, then recheck at an independent point after reseating.

![Side view showing the controller, dummy scope and schematic guide opening](bench-approach.png)

## Verification

The exported STL is a single watertight part. It passed an offline slice. In the digital fit check, the dummy seated against the rear stop with zero solid overlap, and a 4 × 1.5 mm strip passed through all eight openings. Physical fit, retention, hand and cord clearance, and Quest tracking still need a bench test.

**Print STL SHA-256** `612457a2be897a18198d1e3e20835a75c3ab1bf73a354b507ad6a2ad52a50616`

The grip was sized using the right-hand WebXR Touch Plus visualization mesh. The model has no specified manufacturing tolerances. Its appearance in the diagrams is attributed under the accompanying MIT notice. [WebXR Touch Plus reference](https://github.com/immersive-web/webxr-input-profiles/tree/main/packages/assets/profiles/meta-quest-touch-plus) · [Reference asset license](REFERENCE-LICENSE.md) · [Meta tracking and accessory guidance](https://www.meta.com/en-gb/help/quest/163579713458590/)
