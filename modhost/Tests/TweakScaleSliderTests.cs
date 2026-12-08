// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Xunit;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1761: a scale control (<c>UI_ScaleEdit</c>, KSP's editor control that TweakScale's module sets on its field) takes its slider from its intervals, and its
/// <c>incrementSlide</c> is the <c>float[]</c> the DLL's own references name (a metadata read of Scale.dll, not a guess).
/// </summary>
[Collection("NativeWorld")]
public sealed class TweakScaleSliderTests
{
    [Fact]
    public void Scale_control_members_have_the_types_the_dll_references()
    {
        Assert.Equal(typeof(float[]), typeof(UI_ScaleEdit).GetField(nameof(UI_ScaleEdit.incrementSlide))!.FieldType);
        Assert.Equal(typeof(float[]), typeof(UI_ScaleEdit).GetField(nameof(UI_ScaleEdit.intervals))!.FieldType);
        Assert.Equal(typeof(int), typeof(UI_ScaleEdit).GetField(nameof(UI_ScaleEdit.sigFigs))!.FieldType);
    }

    [Fact]
    public void A_scale_control_slides_from_its_first_to_its_last_interval_in_its_smallest_increment()
    {
        var scale = new UI_ScaleEdit { intervals = new[] { 0.1f, 0.5f, 1.25f, 2.5f, 5f }, incrementSlide = new[] { 0.25f, 0.05f, 0.5f } };
        var (min, max, step) = NativeModuleProvider.SliderOf(scale);
        Assert.True(System.Math.Abs(min - 0.1) < 1e-6);
        Assert.True(System.Math.Abs(max - 5.0) < 1e-6);
        Assert.True(System.Math.Abs(step - 0.05) < 1e-6);
    }

    [Fact]
    public void A_scale_control_without_intervals_keeps_its_own_range()
    {
        var scale = new UI_ScaleEdit { minValue = 0.2f, maxValue = 4f, stepIncrement = 0.1f };
        var (min, max, step) = NativeModuleProvider.SliderOf(scale);
        Assert.True(System.Math.Abs(min - 0.2) < 1e-6);
        Assert.True(System.Math.Abs(max - 4.0) < 1e-6);
        Assert.True(System.Math.Abs(step - 0.1) < 1e-6);
    }

    [Fact]
    public void A_plain_slider_keeps_the_stand_in_range()
    {
        var (min, max, step) = NativeModuleProvider.SliderOf(new UI_FloatRange());
        Assert.Equal(0.0, min);
        Assert.Equal(1.0, max);
        Assert.True(System.Math.Abs(step - 0.1) < 1e-6);
    }

    [Fact]
    public void A_scale_value_snaps_to_the_nearest_interval()
    {
        var scale = new UI_ScaleEdit { intervals = new[] { 0.1f, 0.5f, 1.25f, 2.5f, 5f }, incrementSlide = new[] { 0.05f } };
        // 2.5 (2x of the stock 1.25) must reach the module as 2.5, and a value between two stops goes to the nearer one.
        Assert.True(System.Math.Abs(NativeModuleProvider.SnapSlider(scale, 2.5) - 2.5) < 1e-9);
        Assert.True(System.Math.Abs(NativeModuleProvider.SnapSlider(scale, 2.1) - 2.5) < 1e-9);
        Assert.True(System.Math.Abs(NativeModuleProvider.SnapSlider(scale, 200) - 5.0) < 1e-9);
        Assert.True(System.Math.Abs(NativeModuleProvider.SnapSlider(scale, -3) - 0.1) < 1e-6);
    }

    [Fact]
    public void A_plain_slider_snaps_to_its_step_and_range()
    {
        var slider = new UI_FloatRange { minValue = 0f, maxValue = 1f, stepIncrement = 0.25f };
        Assert.True(System.Math.Abs(NativeModuleProvider.SnapSlider(slider, 0.6) - 0.5) < 1e-9);
        Assert.True(System.Math.Abs(NativeModuleProvider.SnapSlider(slider, 7) - 1.0) < 1e-9);
    }

    /// <summary>Plan 2188: a typed number on an unlimited range (Procedural Parts' sandbox sizes) is not held to the slider's 20-unit stop.</summary>
    [Fact]
    public void A_typed_number_on_an_unlimited_range_is_clamped_to_its_minimum_only()
    {
        var unlimited = new UI_FloatEdit { minValue = 0.5f, maxValue = float.PositiveInfinity, incrementSlide = 0.1f };
        Assert.True(System.Math.Abs(NativeModuleProvider.SnapFloatEdit(unlimited, 50.0) - 50.0) < 1e-6);
        Assert.True(System.Math.Abs(NativeModuleProvider.SnapFloatEdit(unlimited, 0.2) - 0.5) < 1e-9);
        Assert.True(System.Math.Abs(NativeModuleProvider.SnapFloatEdit(unlimited, 2.345) - 2.345) < 1e-6);
    }

    [Fact]
    public void A_typed_number_on_a_finite_range_still_snaps_and_clamps_to_its_maximum()
    {
        var finite = new UI_FloatEdit { minValue = 0.5f, maxValue = 4f, incrementSlide = 0.5f };
        Assert.True(System.Math.Abs(NativeModuleProvider.SnapFloatEdit(finite, 50.0) - 4.0) < 1e-9);
        Assert.True(System.Math.Abs(NativeModuleProvider.SnapFloatEdit(finite, 2.1) - 2.0) < 1e-9);
    }

    [Fact]
    public void An_unlimited_slider_still_draws_20_units_past_its_minimum()
    {
        var (min, max, _) = NativeModuleProvider.FloatEditSliderOf(new UI_FloatEdit { minValue = 0.5f, maxValue = float.PositiveInfinity });
        Assert.True(System.Math.Abs(min - 0.5) < 1e-6);
        Assert.True(System.Math.Abs(max - 20.5) < 1e-6);
    }
}
