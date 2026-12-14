# Standards & Sources Register

Every rule implemented in `apps/windows/src/SmartBeam.Core/Measurement/RuleCatalog.cs` must have an entry here. All sources were accessed **2026-12-14**. "Verified" means the numeric values were read from the cited text, or from a government-published reproduction where the primary site blocked automated access. The reproduction used is named.

## Implemented rules

| Rule ID | Values (signed %, − = down) | Source | Revision | Clause | Jurisdiction | Scope | Verified from |
|---|---|---|---|---|---|---|---|
| GB-MOT-412-EU-DIP-LE850 | −2.75 … −0.5 | DVSA MOT inspection manual (cars & passenger vehicles), section 4 | Page updated 27 Nov 2026 | 4.1.2 European dipped beam, centre ≤ 850 mm | Great Britain | In-service | gov.uk primary page |
| GB-MOT-412-EU-DIP-GT850 | −2.75 … −1.25 | same | same | 4.1.2, centre > 850 mm | Great Britain | In-service | gov.uk |
| GB-MOT-412-BA-MAIN-LE850 | V −2.0 … 0; H −2.0 … 0 | same | same | 4.1.2 British American, main beam hot-spot, ≤ 850 mm | Great Britain | In-service | gov.uk |
| GB-MOT-412-BA-MAIN-GT850 | V −2.75 … 0; H −2.0 … 0 | same | same | 4.1.2, > 850 mm | Great Britain | In-service | gov.uk |
| UN-R48-06-6261-LT800 | initial −1.5 … −1.0 (limits −2.5 … −0.5) | UN Regulation No. 48 | 06 series | 6.2.6.1 | UNECE 1958 Agreement | **Type approval** | MLIT Japan copy |
| UN-R48-06-6261-GT1000 | initial −2.0 … −1.5 (limits −3.0 … −1.0) | UN Regulation No. 48 | 06 series | 6.2.6.1 | UNECE | **Type approval** | MLIT Japan copy |
| UN-R48-09-62612-{h} | 0.5 ≤ h ≤ 0.9 m: −(h+1.2) … −0.50; 0.9 < h ≤ 1.2 m: −(2.17h+0.15) … −(2.17h−1.45) | UN Regulation No. 48 | 09 series, Rev.14/Amend.6 (in force 22 Sep 2024) | 6.2.6.1.2 | UNECE | **Type approval** | globalautoregs.com copy of ECE/TRANS/WP.29/2024/28 |
| TECH-* | technician-entered | technician-entered reference (mandatory) | — | — | — | Technician-defined | not verified by the software |
| VEH-{id} | vehicle target ± 0.2 % (the ±0.2 % band is a **workshop choice**) | vehicle record `target_source` | — | — | — | Manufacturer spec. | not verified by the software |

### Notes and caveats

- **UN R48 h** is the height of the **lower edge of the apparent surface**, not the reference centre. When the app computes R48-09 limits from the lamp centre height, the UI says so.
- **UN R48 09 series, 1.2 < h ≤ 1.5 m:** the formula row (M2G/M3G/N2G/N3G only) could not be extracted reliably from the merged table cells. It is **not implemented**: `UnR48Series09Limits` returns null.
- **UN R48 07/08 series** were not checked directly. The 06-series values are labelled with their series.
- **GB MOT, other provisions not encoded:**
  - Not encoded: "white light must not show in the zone formed by the 0 % vertical and 0.5 % horizontal line"; the British-American dipped-beam rules; the flat-top rule. These are listed in the [ROADMAP](../ROADMAP.md).
  - Statutory MOT testing must use DVSA-approved equipment on a certified standing area (MOT testing guide, section D: standing area flat and level within ±6 mm in any 3 m; rails ±2 mm). This product is not such equipment.
- **US in-service tolerances:** N.J.A.C. 13:20-33.23 gives "SAE visual inspection limits" of ±4 in at 25 ft (≈ ±1.33 %) vertical and horizontal, but does not state the reference. Attribution to SAE J599 is unverified. **Not implemented.**

## Documents reviewed but not implemented numerically

| Document | Revision / status | Jurisdiction | Type | Access | Reason not implemented |
|---|---|---|---|---|---|
| UN Regulation No. 149 | 01 series incl. Supplements 1–3 (read via Australian Government instrument F2026L00929) | UNECE | Type approval (lamp) | Public | Photometric and gradient limits (G ≥ 0.13 asymmetric; G ≤ 0.40 at 25 m; linearity 0.2°; visual aim −0.57° / kink ±0.5°) are laboratory requirements needing a photometer. Used only to define the cut-off/elbow vocabulary and the relative sharpness analogue. |
| FMVSS No. 108 (49 CFR 571.108) | eCFR current (read via Cornell LII) | USA | Type approval (self-cert.) | Public | VOL cut-off at 0.4° D (S10.18.9.1.1), G ≥ 0.13 (S10.18.9.1.2), VHAD accuracy < 0.1° (S10.18.8): design/approval requirements, not in-service limits. |
| SAE J599_201511 Lighting Inspection Code | Revised 2015-11 | USA | In-service | **Paywalled** | Numeric content not accessible. |
| SAE J602_201102 Headlamp Aiming Device | Stabilized 2011-02 | USA | Equipment | **Paywalled** | Numeric content not accessible. |
| ISO 10604:2026 (Ed. 2) "Road vehicles — Measuring procedure for aiming of luminous beams of front lighting devices" | Published 2026-01-13, stage 60.60; ISO 10604:1993 withdrawn the same day | International | Procedure / equipment | **Paywalled** | Must be purchased and reviewed in Phase 6. |
| VOSA Headlamp Beam Tester Specification | May 2005, amended July 2005 (hosted by GEA) | Great Britain | Tester approval | Public | Informs the Mode B and alignment design; no accuracy figure stated. |
| MOT testing guide, section D | Updated 16 Nov 2026 | Great Britain | Premises | Public | Standing-area tolerances used in the uncertainty discussion. |

## URLs

- UN R48 Rev.14/Amend.6: https://unece.org/sites/default/files/2025-01/R048r14am6e.pdf (HTTP 403 to automated access; read via https://globalautoregs.com/texts/2099)
- UN R48 06 series copy: https://www.mlit.go.jp/jidosha/un/UN_R048.pdf
- UN R149: https://www.legislation.gov.au/F2026L00929/asmade/2026-07-08/text/original/epub/OEBPS/document_1/document_1.html
- FMVSS 108: https://www.ecfr.gov/current/title-49/section-571.108 (mirror https://www.law.cornell.edu/cfr/text/49/571.108)
- SAE J599: https://saemobilus.sae.org/standards/j599_201511-lighting-inspection-code
- SAE J602: https://saemobilus.sae.org/standards/j602_201102-headlamp-aiming-device-mechanically-aimable-headlamp-units
- N.J.A.C. 13:20-33.23: https://www.law.cornell.edu/regulations/new-jersey/N-J-A-C-13-20-33-23
- ISO 10604:2026: https://committee.iso.org/standard/87235.html; ISO 10604:1993: https://committee.iso.org/standard/18687.html
- MOT inspection manual section 4: https://www.gov.uk/guidance/mot-inspection-manual-for-private-passenger-and-light-commercial-vehicles/4-lamps-reflectors-and-electrical-equipment
- MOT testing guide section D: https://www.gov.uk/guidance/mot-testing-guide/d-requirements-for-authorisation
- VOSA HBT specification: https://gea.co.uk/wp-content/uploads/2022/02/HBT-Spec.-July-05-V1.1.pdf
- MAHA MLT 3000: https://maha.de/headlight-tester-mlt-3000.htm
- Hella Tech World (LED headlamp adjustment / basic setting): https://www.hella.com/techworld/en/technical/automotive-lighting/adjusting-and-replacing-led-headlamps/

## Apple platform sources

| Topic | URL |
|---|---|
| ARKit + AVCaptureSession exclusivity (DTS forum answer) | https://developer.apple.com/forums/thread/677731 |
| configurableCaptureDeviceForPrimaryCamera | https://developer.apple.com/documentation/arkit/arconfiguration/configurablecapturedeviceforprimarycamera |
| WWDC22 "Discover ARKit 6" (4K, high-res frames) | https://developer.apple.com/videos/play/wwdc2022/10126/ |
| High-resolution frame capturing format | https://developer.apple.com/documentation/arkit/arconfiguration/recommendedvideoformatforhighresolutionframecapturing |
| captureHighResolutionFrame(using:) (iOS 26+) | https://developer.apple.com/documentation/arkit/arsession/capturehighresolutionframe(using:completion:) |
| ARFrame.sceneDepth / ARDepthData / ARConfidenceLevel | https://developer.apple.com/documentation/arkit/arframe/scenedepth · https://developer.apple.com/documentation/arkit/ardepthdata/depthmap · https://developer.apple.com/documentation/arkit/arconfidencelevel |
| WWDC22 "Discover advancements in iOS camera capture" (LiDAR depth camera, 256×192) | https://developer.apple.com/videos/play/wwdc2022/110429/ |
| builtInLiDARDepthCamera | https://developer.apple.com/documentation/avfoundation/avcapturedevice/devicetype-swift.struct/builtinlidardepthcamera |
| LiDAR "up to 5 metres" (press release) | https://www.apple.com/newsroom/2020/03/apple-unveils-new-ipad-pro-with-lidar-scanner-and-trackpad-support-in-ipados/ |
| ARCamera / intrinsics / trackingState | https://developer.apple.com/documentation/arkit/arcamera · https://developer.apple.com/documentation/arkit/arcamera/intrinsics |
| AVCameraCalibrationData & distortion LUT | https://developer.apple.com/documentation/avfoundation/avcameracalibrationdata · https://developer.apple.com/documentation/avfoundation/avcameracalibrationdata/lensdistortionlookuptable |
| Intrinsic matrix delivery | https://developer.apple.com/documentation/avfoundation/avcaptureconnection/iscameraintrinsicmatrixdeliveryenabled |
| Geometric distortion correction | https://developer.apple.com/documentation/avfoundation/avcapturedevice/isgeometricdistortioncorrectionsupported |
| Custom exposure / lensPosition / white balance | https://developer.apple.com/documentation/avfoundation/avcapturedevice/setexposuremodecustom(duration:iso:completionhandler:) · https://developer.apple.com/documentation/avfoundation/avcapturedevice/lensposition · https://developer.apple.com/documentation/avfoundation/avcapturedevice/setwhitebalancemodelocked(with:completionhandler:) |
| Bracketing | https://developer.apple.com/documentation/avfoundation/avcapturephotobracketsettings · https://developer.apple.com/documentation/avfoundation/avcapturephotooutput/maxbracketedcapturephotocount |
| RAW / ProRAW | https://developer.apple.com/documentation/avfoundation/capturing-photos-in-raw-and-apple-proraw-formats · https://developer.apple.com/videos/play/wwdc2021/10160/ |
| Video HDR | https://developer.apple.com/documentation/avfoundation/avcapturedevice/isvideohdrenabled |
| Core Motion | https://developer.apple.com/documentation/coremotion/cmdevicemotion · https://developer.apple.com/documentation/coremotion/cmattitudereferenceframe · https://developer.apple.com/documentation/coremotion/getting-processed-device-motion-data |
| Network.framework WebSocket / TLS verify block / NWBrowser | https://developer.apple.com/documentation/network/nwprotocolwebsocket · https://developer.apple.com/documentation/security/sec_protocol_options_set_verify_block(_:_:_:) · https://developer.apple.com/documentation/network/nwbrowser |
| Local network privacy TN3179 | https://developer.apple.com/documentation/technotes/tn3179-understanding-local-network-privacy |
| ATS scope / iOS 17 IP addresses | https://developer.apple.com/documentation/security/preventing-insecure-network-connections · https://developer.apple.com/documentation/bundleresources/information-property-list/nsapptransportsecurity/nsallowslocalnetworking |
| Vision barcodes / rectangles | https://developer.apple.com/documentation/vision/vnbarcodesymbology · https://developer.apple.com/documentation/vision/vndetectrectanglesrequest |
| ARReferenceImage | https://developer.apple.com/documentation/arkit/arreferenceimage |
| Core ML compute units; coremltools | https://developer.apple.com/documentation/coreml/mlcomputeunits · https://github.com/apple/coremltools/releases · https://apple.github.io/coremltools/docs-guides/source/target-conversion-formats.html |
| iPhone tech specs | https://support.apple.com/en-us/111829 (15 Pro) · https://support.apple.com/en-us/111828 (15 Pro Max) · https://support.apple.com/en-us/121031 (16 Pro) |
