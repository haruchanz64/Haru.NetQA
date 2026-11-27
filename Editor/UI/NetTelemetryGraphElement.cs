using System.Collections.Generic;
using NetQAToolkit.Simulation.Telemetry;
using UnityEngine;
using UnityEngine.UIElements;

namespace NetQAToolkit.Editor.UI
{
    /// <summary>
    /// Pure UI Toolkit vector chart using Unity 6 <see cref="Painter2D"/> via <see cref="VisualElement.generateVisualContent"/>
    /// to render live bandwidth (Outbound/Inbound KB/s vs Budget) or applied latency &amp; packet-drop sparklines.
    /// </summary>
    public sealed class NetTelemetryGraphElement : VisualElement
    {
        public enum GraphMode
        {
            Bandwidth = 0,
            LatencyAndLoss = 1
        }

        private readonly GraphMode _mode;
        private readonly List<TelemetrySample> _samples = new List<TelemetrySample>(128);
        private float _budgetKBps;
        private readonly Label _overlayLabel;

        public NetTelemetryGraphElement(GraphMode mode)
        {
            _mode = mode;
            AddToClassList("nqa-graph-box");

            _overlayLabel = new Label("Waiting for telemetry samples...");
            _overlayLabel.style.position = Position.Absolute;
            _overlayLabel.style.left = 8;
            _overlayLabel.style.top = 5;
            _overlayLabel.style.fontSize = 10;
            _overlayLabel.style.color = new Color(0.84f, 0.88f, 0.94f, 0.88f);
            Add(_overlayLabel);

            generateVisualContent += OnGenerateVisualContent;
        }

        /// <summary>
        /// Replaces the plotted telemetry history and schedules a vector repaint.
        /// </summary>
        public void SetData(IReadOnlyList<TelemetrySample> samples, float budgetKBps)
        {
            _samples.Clear();
            _budgetKBps = budgetKBps;

            if (samples != null && samples.Count > 0)
            {
                int maxVisible = 120;
                int start = Mathf.Max(0, samples.Count - maxVisible);
                for (int i = start; i < samples.Count; i++)
                {
                    _samples.Add(samples[i]);
                }

                var latest = _samples[_samples.Count - 1];
                if (_mode == GraphMode.Bandwidth)
                {
                    _overlayLabel.text =
                        $"Out: {latest.outboundKBps:F2} KB/s (Blue)  |  In: {latest.inboundKBps:F2} KB/s (Green)  |  Budget: {_budgetKBps:F1} KB/s (Red)";
                }
                else
                {
                    _overlayLabel.text =
                        $"Avg Applied Latency: {latest.avgAppliedLatencyMs:F1} ms (Amber)  |  Drops: {latest.droppedPackets} (Red)  |  Burst: {(latest.inBadBurstState ? "BAD" : "OK")}";
                }
            }
            else
            {
                _overlayLabel.text = _mode == GraphMode.Bandwidth
                    ? "Waiting for traffic samples (Blue = Out, Green = In, Red = Budget)..."
                    : "Waiting for traffic samples (Amber = Latency ms, Red = Drops)...";
            }

            MarkDirtyRepaint();
        }

        private void OnGenerateVisualContent(MeshGenerationContext ctx)
        {
            Rect rect = contentRect;
            if (rect.width <= 4f || rect.height <= 4f)
            {
                return;
            }

            var painter = ctx.painter2D;
            const float padLeft = 6f;
            const float padRight = 6f;
            const float padTop = 22f;
            const float padBottom = 6f;

            float plotW = Mathf.Max(1f, rect.width - padLeft - padRight);
            float plotH = Mathf.Max(1f, rect.height - padTop - padBottom);
            float baseY = padTop + plotH;

            // Subtle horizontal grid lines
            painter.lineWidth = 1f;
            painter.strokeColor = new Color(1f, 1f, 1f, 0.08f);
            for (int g = 0; g <= 3; g++)
            {
                float y = padTop + (plotH * g / 3f);
                painter.BeginPath();
                painter.MoveTo(new Vector2(padLeft, y));
                painter.LineTo(new Vector2(padLeft + plotW, y));
                painter.Stroke();
            }

            if (_samples.Count == 0)
            {
                return;
            }

            if (_mode == GraphMode.Bandwidth)
            {
                DrawBandwidthSeries(painter, padLeft, padTop, plotW, plotH, baseY);
            }
            else
            {
                DrawLatencyAndLossSeries(painter, padLeft, padTop, plotW, plotH, baseY);
            }
        }

        private void DrawBandwidthSeries(Painter2D painter, float padLeft, float padTop, float plotW, float plotH, float baseY)
        {
            float peak = Mathf.Max(_budgetKBps * 1.25f, 16f);
            for (int i = 0; i < _samples.Count; i++)
            {
                peak = Mathf.Max(peak, _samples[i].outboundKBps, _samples[i].inboundKBps);
            }

            // Outbound polyline (blue)
            DrawPolyline(
                painter,
                padLeft,
                plotW,
                plotH,
                baseY,
                peak,
                s => s.outboundKBps,
                new Color(0.28f, 0.70f, 1f, 0.95f),
                new Color(0.28f, 0.70f, 1f, 0.16f));

            // Inbound polyline (green)
            DrawPolyline(
                painter,
                padLeft,
                plotW,
                plotH,
                baseY,
                peak,
                s => s.inboundKBps,
                new Color(0.32f, 0.90f, 0.56f, 0.95f),
                new Color(0.32f, 0.90f, 0.56f, 0.14f));

            // Budget reference line (red)
            if (_budgetKBps > 0f)
            {
                float norm = Mathf.Clamp01(_budgetKBps / peak);
                float budgetY = baseY - (norm * plotH);
                painter.lineWidth = 1.5f;
                painter.strokeColor = new Color(1f, 0.36f, 0.32f, 0.9f);
                painter.BeginPath();
                painter.MoveTo(new Vector2(padLeft, budgetY));
                painter.LineTo(new Vector2(padLeft + plotW, budgetY));
                painter.Stroke();
            }
        }

        private void DrawLatencyAndLossSeries(Painter2D painter, float padLeft, float padTop, float plotW, float plotH, float baseY)
        {
            float peakLatency = 50f;
            int peakDrops = 4;
            for (int i = 0; i < _samples.Count; i++)
            {
                peakLatency = Mathf.Max(peakLatency, _samples[i].avgAppliedLatencyMs);
                peakDrops = Mathf.Max(peakDrops, _samples[i].droppedPackets);
            }

            int count = _samples.Count;
            float stepX = count > 1 ? plotW / (count - 1) : plotW;
            float barW = Mathf.Clamp(plotW / Mathf.Max(12, count) * 0.65f, 2f, 8f);

            // Burst-state background highlight & dropped-packet bars
            for (int i = 0; i < count; i++)
            {
                var sample = _samples[i];
                float x = count > 1 ? padLeft + (i * stepX) : padLeft + (plotW * 0.5f);

                if (sample.inBadBurstState)
                {
                    painter.fillColor = new Color(1f, 0.55f, 0.18f, 0.16f);
                    painter.BeginPath();
                    painter.MoveTo(new Vector2(x - barW * 0.5f, padTop));
                    painter.LineTo(new Vector2(x + barW * 0.5f, padTop));
                    painter.LineTo(new Vector2(x + barW * 0.5f, baseY));
                    painter.LineTo(new Vector2(x - barW * 0.5f, baseY));
                    painter.ClosePath();
                    painter.Fill();
                }

                if (sample.droppedPackets > 0)
                {
                    float dropNorm = Mathf.Clamp01(sample.droppedPackets / (float)peakDrops);
                    float h = Mathf.Max(4f, dropNorm * plotH * 0.65f);
                    painter.fillColor = new Color(0.95f, 0.28f, 0.28f, 0.78f);
                    painter.BeginPath();
                    painter.MoveTo(new Vector2(x - barW * 0.5f, baseY - h));
                    painter.LineTo(new Vector2(x + barW * 0.5f, baseY - h));
                    painter.LineTo(new Vector2(x + barW * 0.5f, baseY));
                    painter.LineTo(new Vector2(x - barW * 0.5f, baseY));
                    painter.ClosePath();
                    painter.Fill();
                }
            }

            // Applied latency polyline (amber)
            DrawPolyline(
                painter,
                padLeft,
                plotW,
                plotH,
                baseY,
                peakLatency * 1.15f,
                s => s.avgAppliedLatencyMs,
                new Color(1f, 0.78f, 0.24f, 0.96f),
                new Color(1f, 0.78f, 0.24f, 0.12f));
        }

        private void DrawPolyline(
            Painter2D painter,
            float padLeft,
            float plotW,
            float plotH,
            float baseY,
            float maxVal,
            System.Func<TelemetrySample, float> selector,
            Color strokeColor,
            Color fillColor)
        {
            int count = _samples.Count;
            if (count == 0 || maxVal <= 0f) return;

            if (count == 1)
            {
                float norm = Mathf.Clamp01(selector(_samples[0]) / maxVal);
                float y = baseY - (norm * plotH);
                painter.lineWidth = 2f;
                painter.strokeColor = strokeColor;
                painter.BeginPath();
                painter.MoveTo(new Vector2(padLeft, y));
                painter.LineTo(new Vector2(padLeft + plotW, y));
                painter.Stroke();
                return;
            }

            float stepX = plotW / (count - 1);

            // Area fill
            painter.fillColor = fillColor;
            painter.BeginPath();
            painter.MoveTo(new Vector2(padLeft, baseY));
            for (int i = 0; i < count; i++)
            {
                float x = padLeft + (i * stepX);
                float y = baseY - (Mathf.Clamp01(selector(_samples[i]) / maxVal) * plotH);
                painter.LineTo(new Vector2(x, y));
            }
            painter.LineTo(new Vector2(padLeft + plotW, baseY));
            painter.ClosePath();
            painter.Fill();

            // Stroke line
            painter.lineWidth = 2f;
            painter.lineJoin = LineJoin.Round;
            painter.lineCap = LineCap.Round;
            painter.strokeColor = strokeColor;
            painter.BeginPath();
            for (int i = 0; i < count; i++)
            {
                float x = padLeft + (i * stepX);
                float y = baseY - (Mathf.Clamp01(selector(_samples[i]) / maxVal) * plotH);
                if (i == 0) painter.MoveTo(new Vector2(x, y));
                else painter.LineTo(new Vector2(x, y));
            }
            painter.Stroke();
        }
    }
}
