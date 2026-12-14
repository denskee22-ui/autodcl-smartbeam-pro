"""Tiny U-Net for the SmartBeam assist model (requires torch; NOT run in the authoring environment).

Heads
  1. seg      : 1-channel logits, P(pixel is above the low-beam cut-off)            (B, 1, H, W)
  2. heatmap  : 1-channel logits, elbow keypoint heatmap                              (B, 1, H, W)
  aux (from the bottleneck, global-average-pooled):
     beam     : low / high / none                                                    (B, 3)
     traffic  : RHT / LHT                                                            (B, 2)
     flags    : saturated, invalid_frame, irregular_shape, excess_scatter            (B, 4)

base=16 gives roughly 0.5 M parameters by hand count (verify with `python model.py`); hard limit 2 M.
The model output is ADVISORY ONLY. The measurement is always produced by the deterministic, calibrated
pipeline; the app may show model output beside it, never instead of it.
"""
from __future__ import annotations

import torch
import torch.nn as nn
import torch.nn.functional as F

MAX_PARAMS = 2_000_000


def block(cin: int, cout: int) -> nn.Sequential:
    return nn.Sequential(
        nn.Conv2d(cin, cout, 3, padding=1, bias=False), nn.BatchNorm2d(cout), nn.ReLU(inplace=True),
        nn.Conv2d(cout, cout, 3, padding=1, bias=False), nn.BatchNorm2d(cout), nn.ReLU(inplace=True),
    )


class TinyUNet(nn.Module):
    def __init__(self, in_ch: int = 1, base: int = 16, n_beam: int = 3, n_traffic: int = 2, n_flags: int = 4):
        super().__init__()
        c1, c2, c3, c4 = base, base * 2, base * 4, base * 8
        self.e1, self.e2, self.e3, self.e4 = block(in_ch, c1), block(c1, c2), block(c2, c3), block(c3, c4)
        self.pool = nn.MaxPool2d(2)
        self.u3 = nn.ConvTranspose2d(c4, c3, 2, stride=2)
        self.d3 = block(c3 * 2, c3)
        self.u2 = nn.ConvTranspose2d(c3, c2, 2, stride=2)
        self.d2 = block(c2 * 2, c2)
        self.u1 = nn.ConvTranspose2d(c2, c1, 2, stride=2)
        self.d1 = block(c1 * 2, c1)
        self.seg_head = nn.Conv2d(c1, 1, 1)
        self.hm_head = nn.Conv2d(c1, 1, 1)
        self.cls = nn.Sequential(nn.Flatten(), nn.Linear(c4, 64), nn.ReLU(inplace=True), nn.Dropout(0.2))
        self.beam_head = nn.Linear(64, n_beam)
        self.traffic_head = nn.Linear(64, n_traffic)
        self.flag_head = nn.Linear(64, n_flags)

    def forward(self, x: torch.Tensor) -> dict[str, torch.Tensor]:
        # Input: scene-linear [0, 1]. A sqrt compresses the dynamic range (dark side of the cut-off matters).
        x = torch.sqrt(torch.clamp(x, min=0.0) + 1e-6)
        e1 = self.e1(x)
        e2 = self.e2(self.pool(e1))
        e3 = self.e3(self.pool(e2))
        e4 = self.e4(self.pool(e3))  # bottleneck, 1/8 resolution
        d3 = self.d3(torch.cat([self.u3(e4), e3], 1))
        d2 = self.d2(torch.cat([self.u2(d3), e2], 1))
        d1 = self.d1(torch.cat([self.u1(d2), e1], 1))
        g = self.cls(F.adaptive_avg_pool2d(e4, 1))
        return {
            "seg": self.seg_head(d1),
            "heatmap": self.hm_head(d1),
            "beam": self.beam_head(g),
            "traffic": self.traffic_head(g),
            "flags": self.flag_head(g),
        }


class InferenceWrapper(nn.Module):
    """Tuple-output, probability-space wrapper used for tracing / Core ML conversion."""

    def __init__(self, net: TinyUNet):
        super().__init__()
        self.net = net

    def forward(self, x: torch.Tensor):
        o = self.net(x)
        return (torch.sigmoid(o["seg"]), torch.sigmoid(o["heatmap"]), torch.softmax(o["beam"], 1),
                torch.softmax(o["traffic"], 1), torch.sigmoid(o["flags"]))


def count_params(m: nn.Module) -> int:
    return sum(p.numel() for p in m.parameters())


if __name__ == "__main__":
    net = TinyUNet()
    n = count_params(net)
    out = net(torch.zeros(1, 1, 336, 656))
    print(f"TinyUNet params: {n:,} (limit {MAX_PARAMS:,})", {k: tuple(v.shape) for k, v in out.items()})
    assert n < MAX_PARAMS, "parameter budget exceeded"
