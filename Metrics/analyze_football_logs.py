#!/usr/bin/env python3
"""
Analyze KartFootball / Football server-side telemetry and post-match feedback.

Default layout expected from the Unity server:

    results/
      ServerSideCSVs/*.csv
      HumanFeedbackCSVs/*.csv

Outputs:

    all_samples_enriched.csv
    match_kart_summary.csv
    degraded_window_summary.csv
    takeover_window_summary.csv
    lateral_takeover_impact.csv
    lateral_takeover_impact_summary.csv
    feedback_enriched.csv
    feedback_summary.csv
    scenario_summary.csv
    scenario_feedback_summary.csv
    scenario_comparison.csv
    charts/*.png

Usage:

    python Metrics/analyze_football_logs.py

    python Metrics/analyze_football_logs.py \
        --log-dir /home/drew/tesi/Football/results/ServerSideCSVs \
        --feedback-dir /home/drew/tesi/Football/results/HumanFeedbackCSVs \
        --out-dir /home/drew/tesi/Football/results/Analysis
"""

from __future__ import annotations

import argparse
import sys
from pathlib import Path
from typing import Optional

import numpy as np
import pandas as pd
import matplotlib.pyplot as plt


BOOL_COLUMNS = [
    "is_human",
    "is_degraded",
    "takeover_active",
]

TEXT_COLUMNS = [
    "blind_test_id",
    "match_id",
    "run_id",
    "model_id",
    "scenario_id",
    "experiment",
    "match_phase",
    "kart_name",
    "display_name",
    "team",
    "control_source",
    "source_file",
]

NUMERIC_COLUMNS = [
    "sample_index",
    "session_index",
    "unity_time",
    "match_time",
    "blue_score",
    "orange_score",
    "network_object_id",
    "owner_client_id",
    "slot",
    "latency_ms",
    "configured_packet_loss_percent",
    "received_inputs",
    "dropped_inputs",
    "sample_received_inputs",
    "sample_dropped_inputs",
    "sample_drop_ratio",
    "position_x",
    "position_y",
    "position_z",
    "forward_speed",
    "world_speed",
    "sample_displacement",
    "ball_touches",
    "meaningful_ball_touches",
    "ball_touch_impulse",
    "ball_control_seconds",
    "distance_travelled_with_last_touch",
    "successful_passes",
    "passes_received",
    "intercepted_passes",
    "possession_losses",
    "goals_scored",
    "assists",
    "own_goals",
    "goals_conceded_while_on_field",
    "team_goals",
    "team_goals_conceded",
    "shot_attempts",
    "shots_on_target",
    "wall_collisions",
    "opponent_collisions",
    "teammate_collisions",
    "ball_collisions",
    "total_collisions",
    "collisions_with_degraded_karts",
    "collisions_with_takeover_karts",
    "total_collision_impulse",
    "wall_collision_impulse",
    "opponent_collision_impulse",
    "distance_travelled",
    "average_speed",
    "maximum_speed",
    "idle_seconds",
    "stuck_events",
    "distance_to_ball",
    "distance_to_own_goal",
    "distance_to_opponent_goal",
    "distance_to_nearest_teammate",
    "distance_to_nearest_opponent",
    "takeover_activation_count",
    "takeover_active_seconds",
    "degradation_episode_count",
    "degradation_active_seconds",
    "human_ball_touches",
    "takeover_ball_touches",
    "human_successful_passes",
    "takeover_successful_passes",
    "human_goals",
    "takeover_goals",
    "human_collisions",
    "takeover_collisions",
]

CUMULATIVE_COLUMNS = [
    "received_inputs",
    "dropped_inputs",
    "ball_touches",
    "meaningful_ball_touches",
    "ball_touch_impulse",
    "ball_control_seconds",
    "distance_travelled_with_last_touch",
    "successful_passes",
    "passes_received",
    "intercepted_passes",
    "possession_losses",
    "goals_scored",
    "assists",
    "own_goals",
    "goals_conceded_while_on_field",
    "team_goals",
    "team_goals_conceded",
    "shot_attempts",
    "shots_on_target",
    "wall_collisions",
    "opponent_collisions",
    "teammate_collisions",
    "ball_collisions",
    "total_collisions",
    "collisions_with_degraded_karts",
    "collisions_with_takeover_karts",
    "total_collision_impulse",
    "wall_collision_impulse",
    "opponent_collision_impulse",
    "distance_travelled",
    "idle_seconds",
    "stuck_events",
    "takeover_activation_count",
    "takeover_active_seconds",
    "degradation_episode_count",
    "degradation_active_seconds",
    "human_ball_touches",
    "takeover_ball_touches",
    "human_successful_passes",
    "takeover_successful_passes",
    "human_goals",
    "takeover_goals",
    "human_collisions",
    "takeover_collisions",
]

FEEDBACK_NUMERIC_COLUMNS = [
    "session_index",
    "client_id",
    "kart_input_responsiveness",
    "perceived_control",
    "trajectory_coherence",
    "input_mismatch",
    "motion_smoothness",
    "unnatural_corrections",
    "frustration",
    "performance_satisfaction",
]

AUTO_COMPARISON_PAIRS = [
    ("bad_without_takeover", "bad_with_takeover"),
    ("degraded_without_takeover", "degraded_with_takeover"),
    ("normal", "bad_without_takeover"),
    ("normal", "bad_with_takeover"),
]


def read_csv_folder(folder: Path, kind: str) -> pd.DataFrame:
    files = sorted(folder.glob("*.csv"))
    if not files:
        raise FileNotFoundError(f"No {kind} CSV files found in: {folder}")

    frames: list[pd.DataFrame] = []
    for file in files:
        try:
            df = pd.read_csv(file, engine="python", on_bad_lines="warn")
        except Exception as exc:
            print(f"[WARN] Skipping unreadable {kind} file {file.name}: {exc}", file=sys.stderr)
            continue

        if df.empty:
            print(f"[WARN] Skipping empty {kind} file: {file.name}", file=sys.stderr)
            continue

        df["source_file"] = file.name
        frames.append(df)

    if not frames:
        raise RuntimeError(f"No valid {kind} CSV files could be loaded.")

    return pd.concat(frames, ignore_index=True)


def clean_samples(df: pd.DataFrame, human_only: bool) -> pd.DataFrame:
    df = df.copy()

    for col in TEXT_COLUMNS:
        if col not in df.columns:
            df[col] = "unknown"
        df[col] = df[col].astype(str).str.replace("\n", " ", regex=False).str.strip()

    for col in BOOL_COLUMNS:
        if col not in df.columns:
            df[col] = 0
        df[col] = pd.to_numeric(df[col], errors="coerce").fillna(0).astype(int).astype(bool)

    for col in NUMERIC_COLUMNS:
        if col not in df.columns:
            df[col] = np.nan
        df[col] = pd.to_numeric(df[col], errors="coerce")

    if human_only:
        df = df[df["is_human"].eq(True)].copy()
        if df.empty:
            raise RuntimeError("After filtering is_human == 1, no rows remained. Use --include-ai to include bots.")

    df["match_key"] = (
        df["source_file"].astype(str) + "|" +
        df["match_id"].astype(str) + "|" +
        df["session_index"].astype(str)
    )

    network_id = df["network_object_id"].fillna(-1).astype(int).astype(str)
    df["kart_key"] = df["match_key"] + "|" + df["kart_name"].astype(str) + "|" + network_id

    df["match_phase_norm"] = df["match_phase"].astype(str).str.strip().str.lower()
    df["is_playing_sample"] = df["match_phase_norm"].eq("playing")
    df["is_analysis_sample"] = df["match_phase_norm"].isin(["playing", "finished"])

    sort_cols = ["match_key", "kart_key", "match_time", "unity_time", "sample_index"]
    df = df.sort_values(sort_cols, kind="mergesort").reset_index(drop=True)

    df["dt"] = df.groupby("kart_key")["match_time"].diff()
    df["dt"] = df["dt"].where(df["dt"].between(0, 5), np.nan)
    fallback_dt = df.loc[df["dt"].gt(0), "dt"].median()
    if pd.isna(fallback_dt):
        fallback_dt = 0.25
    df["dt"] = df["dt"].fillna(fallback_dt)

    for col in CUMULATIVE_COLUMNS:
        if col not in df.columns:
            continue

        delta_col = f"{col}_delta"
        df[delta_col] = df.groupby("kart_key")[col].diff().fillna(0)
        reset_mask = df[delta_col] < 0
        df.loc[reset_mask, delta_col] = df.loc[reset_mask, col]
        df[delta_col] = df[delta_col].clip(lower=0)

    denom = df["received_inputs_delta"] + df["dropped_inputs_delta"]
    df["input_drop_rate_sample"] = np.where(denom > 0, df["dropped_inputs_delta"] / denom, np.nan)

    df["score_total"] = df["blue_score"].fillna(0) + df["orange_score"].fillna(0)
    return df


def clean_feedback(df: pd.DataFrame) -> pd.DataFrame:
    df = df.copy()

    text_cols = [
        "timestamp_utc",
        "questionnaire_version",
        "blind_test_id",
        "match_id",
        "run_id",
        "model_id",
        "scenario_id",
        "match_phase",
        "comment",
        "source_file",
    ]

    for col in text_cols:
        if col not in df.columns:
            df[col] = ""
        df[col] = df[col].astype(str).str.replace("\n", " ", regex=False).str.strip()

    for col in FEEDBACK_NUMERIC_COLUMNS:
        if col not in df.columns:
            df[col] = np.nan
        df[col] = pd.to_numeric(df[col], errors="coerce")

    # Higher is better versions of negative questionnaire items.
    df["input_mismatch_reversed"] = 8 - df["input_mismatch"]
    df["unnatural_corrections_reversed"] = 8 - df["unnatural_corrections"]
    df["frustration_reversed"] = 8 - df["frustration"]
    df["input_match"] = 8 - df["input_mismatch"]
    df["natural_corrections"] = 8 - df["unnatural_corrections"]
    df["low_frustration"] = 8 - df["frustration"]

    positive_cols = [
        "kart_input_responsiveness",
        "perceived_control",
        "trajectory_coherence",
        "input_match",
        "motion_smoothness",
        "natural_corrections",
        "low_frustration",
        "performance_satisfaction",
    ]
    df["subjective_qoe_mean"] = df[positive_cols].mean(axis=1, skipna=True)

    seamlessness_cols = [
        "kart_input_responsiveness",
        "perceived_control",
        "trajectory_coherence",
        "input_mismatch_reversed",
        "motion_smoothness",
        "unnatural_corrections_reversed",
        "frustration_reversed",
    ]
    df["subjective_seamlessness"] = df[seamlessness_cols].mean(axis=1, skipna=True)

    agency_cols = [
        "perceived_control",
        "trajectory_coherence",
        "input_mismatch_reversed",
    ]
    df["subjective_agency"] = df[agency_cols].mean(axis=1, skipna=True)

    driving_qoe_cols = [
        "kart_input_responsiveness",
        "motion_smoothness",
        "unnatural_corrections_reversed",
    ]
    df["subjective_driving_qoe"] = df[driving_qoe_cols].mean(axis=1, skipna=True)

    df["feedback_key"] = df["match_id"].astype(str) + "|" + df["client_id"].astype(str)
    return df


def first_valid(series: pd.Series):
    s = series.dropna()
    return s.iloc[0] if len(s) else np.nan


def last_valid(series: pd.Series):
    s = series.dropna()
    return s.iloc[-1] if len(s) else np.nan


def safe_ratio(num: float, den: float) -> float:
    if den == 0 or pd.isna(den):
        return np.nan
    return num / den


def safe_ratio_series(num: pd.Series, den: pd.Series) -> pd.Series:
    den = den.replace(0, np.nan)
    return num / den


def sum_delta(g: pd.DataFrame, col: str) -> float:
    delta_col = f"{col}_delta"
    if delta_col not in g.columns:
        return np.nan
    return float(g[delta_col].sum())


def last_counter(g: pd.DataFrame, col: str) -> float:
    if col not in g.columns:
        return np.nan
    value = last_valid(g[col])
    return float(value) if pd.notna(value) else np.nan


def match_duration(g: pd.DataFrame) -> float:
    if g.empty:
        return 0.0
    min_t = g["match_time"].min()
    max_t = g["match_time"].max()
    if pd.isna(min_t) or pd.isna(max_t):
        return float(g["dt"].sum())
    return float(max(0.0, max_t - min_t))


def summarize_match_karts(df: pd.DataFrame) -> pd.DataFrame:
    samples = df[df["is_analysis_sample"]].copy()
    if samples.empty:
        raise RuntimeError("No rows with match_phase == Playing or Finished were found.")

    rows = []
    for (match_key, kart_key), g in samples.groupby(["match_key", "kart_key"], sort=False):
        g = g.sort_values(["match_time", "unity_time", "sample_index"])
        playing = g[g["is_playing_sample"]]
        if playing.empty:
            continue

        degraded = playing[playing["is_degraded"]]
        takeover = playing[playing["takeover_active"]]
        takeover_degraded = playing[playing["is_degraded"] & playing["takeover_active"]]

        duration = match_duration(playing)
        degraded_duration = float(degraded["dt"].sum())
        takeover_duration = float(takeover["dt"].sum())
        takeover_degraded_duration = float(takeover_degraded["dt"].sum())

        received_total = sum_delta(playing, "received_inputs")
        dropped_total = sum_delta(playing, "dropped_inputs")
        received_degraded = sum_delta(degraded, "received_inputs")
        dropped_degraded = sum_delta(degraded, "dropped_inputs")

        rows.append({
            "match_key": match_key,
            "kart_key": kart_key,
            "source_file": first_valid(g["source_file"]),
            "blind_test_id": first_valid(g["blind_test_id"]),
            "match_id": first_valid(g["match_id"]),
            "run_id": first_valid(g["run_id"]),
            "model_id": first_valid(g["model_id"]),
            "scenario_id": first_valid(g["scenario_id"]),
            "experiment": first_valid(g["experiment"]),
            "session_index": first_valid(g["session_index"]),
            "kart_name": first_valid(g["kart_name"]),
            "display_name": first_valid(g["display_name"]),
            "team": first_valid(g["team"]),
            "slot": first_valid(g["slot"]),
            "owner_client_id": first_valid(g["owner_client_id"]),
            "is_human": bool(first_valid(g["is_human"])),
            "duration_s": duration,
            "degraded_duration_s": degraded_duration,
            "degraded_pct": 100 * safe_ratio(degraded_duration, duration),
            "takeover_duration_s": takeover_duration,
            "takeover_pct_total": 100 * safe_ratio(takeover_duration, duration),
            "takeover_pct_when_degraded": 100 * safe_ratio(takeover_degraded_duration, degraded_duration),
            "avg_forward_speed": playing["forward_speed"].mean(),
            "avg_world_speed": playing["world_speed"].mean(),
            "max_world_speed": playing["world_speed"].max(),
            "avg_latency_ms": playing["latency_ms"].mean(),
            "max_latency_ms": playing["latency_ms"].max(),
            "avg_latency_ms_degraded": degraded["latency_ms"].mean() if not degraded.empty else np.nan,
            "input_drop_rate": safe_ratio(dropped_total, received_total + dropped_total),
            "input_drop_rate_degraded": safe_ratio(dropped_degraded, received_degraded + dropped_degraded),
            "blue_score_final": last_valid(g["blue_score"]),
            "orange_score_final": last_valid(g["orange_score"]),
            "team_goals": last_counter(g, "team_goals"),
            "team_goals_conceded": last_counter(g, "team_goals_conceded"),
            "goals_scored": sum_delta(playing, "goals_scored"),
            "assists": sum_delta(playing, "assists"),
            "own_goals": sum_delta(playing, "own_goals"),
            "goals_conceded_while_on_field": sum_delta(playing, "goals_conceded_while_on_field"),
            "ball_touches": sum_delta(playing, "ball_touches"),
            "meaningful_ball_touches": sum_delta(playing, "meaningful_ball_touches"),
            "ball_touch_impulse": sum_delta(playing, "ball_touch_impulse"),
            "ball_control_seconds": sum_delta(playing, "ball_control_seconds"),
            "distance_travelled_with_last_touch": sum_delta(playing, "distance_travelled_with_last_touch"),
            "successful_passes": sum_delta(playing, "successful_passes"),
            "passes_received": sum_delta(playing, "passes_received"),
            "intercepted_passes": sum_delta(playing, "intercepted_passes"),
            "possession_losses": sum_delta(playing, "possession_losses"),
            "shot_attempts": sum_delta(playing, "shot_attempts"),
            "shots_on_target": sum_delta(playing, "shots_on_target"),
            "wall_collisions": sum_delta(playing, "wall_collisions"),
            "opponent_collisions": sum_delta(playing, "opponent_collisions"),
            "teammate_collisions": sum_delta(playing, "teammate_collisions"),
            "ball_collisions": sum_delta(playing, "ball_collisions"),
            "total_collisions": sum_delta(playing, "total_collisions"),
            "collisions_with_degraded_karts": sum_delta(playing, "collisions_with_degraded_karts"),
            "collisions_with_takeover_karts": sum_delta(playing, "collisions_with_takeover_karts"),
            "total_collision_impulse": sum_delta(playing, "total_collision_impulse"),
            "wall_collision_impulse": sum_delta(playing, "wall_collision_impulse"),
            "opponent_collision_impulse": sum_delta(playing, "opponent_collision_impulse"),
            "distance_travelled": sum_delta(playing, "distance_travelled"),
            "idle_seconds": sum_delta(playing, "idle_seconds"),
            "stuck_events": sum_delta(playing, "stuck_events"),
            "average_distance_to_ball": playing["distance_to_ball"].replace(-1, np.nan).mean(),
            "average_distance_to_own_goal": playing["distance_to_own_goal"].replace(-1, np.nan).mean(),
            "average_distance_to_opponent_goal": playing["distance_to_opponent_goal"].replace(-1, np.nan).mean(),
            "average_distance_to_nearest_teammate": playing["distance_to_nearest_teammate"].replace(-1, np.nan).mean(),
            "average_distance_to_nearest_opponent": playing["distance_to_nearest_opponent"].replace(-1, np.nan).mean(),
            "takeover_activation_count": sum_delta(playing, "takeover_activation_count"),
            "takeover_active_seconds": sum_delta(playing, "takeover_active_seconds"),
            "degradation_episode_count": sum_delta(playing, "degradation_episode_count"),
            "degradation_active_seconds": sum_delta(playing, "degradation_active_seconds"),
            "human_ball_touches": sum_delta(playing, "human_ball_touches"),
            "takeover_ball_touches": sum_delta(playing, "takeover_ball_touches"),
            "human_successful_passes": sum_delta(playing, "human_successful_passes"),
            "takeover_successful_passes": sum_delta(playing, "takeover_successful_passes"),
            "human_goals": sum_delta(playing, "human_goals"),
            "takeover_goals": sum_delta(playing, "takeover_goals"),
            "human_collisions": sum_delta(playing, "human_collisions"),
            "takeover_collisions": sum_delta(playing, "takeover_collisions"),
        })

    if not rows:
        raise RuntimeError("No match/kart sessions could be summarized.")

    summary = pd.DataFrame(rows)
    summary["pass_success_ratio"] = summary.apply(
        lambda r: safe_ratio(r["successful_passes"], r["successful_passes"] + r["possession_losses"]),
        axis=1,
    )
    summary["shot_on_target_ratio"] = summary.apply(
        lambda r: safe_ratio(r["shots_on_target"], r["shot_attempts"]),
        axis=1,
    )
    summary["touches_per_minute"] = 60 * summary["meaningful_ball_touches"] / summary["duration_s"].replace(0, np.nan)
    return summary


def summarize_state_windows(df: pd.DataFrame, state_col: str, window_label: str) -> pd.DataFrame:
    playing = df[df["is_playing_sample"]].copy()
    if playing.empty or state_col not in playing.columns:
        return pd.DataFrame()

    playing["state_change_id"] = (
        playing.groupby("kart_key")[state_col]
        .transform(lambda s: s.ne(s.shift()).cumsum())
    )

    active = playing[playing[state_col]].copy()
    if active.empty:
        return pd.DataFrame()

    active["window_key"] = active["kart_key"] + "|" + active["state_change_id"].astype(str)
    rows = []

    for window_key, g in active.groupby("window_key", sort=False):
        g = g.sort_values(["match_time", "unity_time", "sample_index"])
        duration = float(g["dt"].sum())
        received = sum_delta(g, "received_inputs")
        dropped = sum_delta(g, "dropped_inputs")

        rows.append({
            "window_key": window_key,
            "window_type": window_label,
            "match_key": first_valid(g["match_key"]),
            "kart_key": first_valid(g["kart_key"]),
            "source_file": first_valid(g["source_file"]),
            "blind_test_id": first_valid(g["blind_test_id"]),
            "match_id": first_valid(g["match_id"]),
            "run_id": first_valid(g["run_id"]),
            "model_id": first_valid(g["model_id"]),
            "scenario_id": first_valid(g["scenario_id"]),
            "experiment": first_valid(g["experiment"]),
            "session_index": first_valid(g["session_index"]),
            "kart_name": first_valid(g["kart_name"]),
            "display_name": first_valid(g["display_name"]),
            "team": first_valid(g["team"]),
            "owner_client_id": first_valid(g["owner_client_id"]),
            "is_human": bool(first_valid(g["is_human"])),
            "start_match_time": g["match_time"].min(),
            "end_match_time": g["match_time"].max(),
            "duration_s": duration,
            "takeover_duration_s": float(g.loc[g["takeover_active"], "dt"].sum()),
            "takeover_pct": 100 * safe_ratio(float(g.loc[g["takeover_active"], "dt"].sum()), duration),
            "avg_forward_speed": g["forward_speed"].mean(),
            "avg_world_speed": g["world_speed"].mean(),
            "avg_latency_ms": g["latency_ms"].mean(),
            "max_latency_ms": g["latency_ms"].max(),
            "input_drop_rate": safe_ratio(dropped, received + dropped),
            "meaningful_ball_touches": sum_delta(g, "meaningful_ball_touches"),
            "successful_passes": sum_delta(g, "successful_passes"),
            "possession_losses": sum_delta(g, "possession_losses"),
            "goals_scored": sum_delta(g, "goals_scored"),
            "assists": sum_delta(g, "assists"),
            "shot_attempts": sum_delta(g, "shot_attempts"),
            "wall_collisions": sum_delta(g, "wall_collisions"),
            "opponent_collisions": sum_delta(g, "opponent_collisions"),
            "teammate_collisions": sum_delta(g, "teammate_collisions"),
            "ball_collisions": sum_delta(g, "ball_collisions"),
            "total_collisions": sum_delta(g, "total_collisions"),
            "collisions_with_degraded_karts": sum_delta(g, "collisions_with_degraded_karts"),
            "collisions_with_takeover_karts": sum_delta(g, "collisions_with_takeover_karts"),
            "stuck_events": sum_delta(g, "stuck_events"),
        })

    return pd.DataFrame(rows)


def summarize_lateral_takeover_impact(
    df: pd.DataFrame,
    proximity_radius: float,
) -> tuple[pd.DataFrame, pd.DataFrame]:
    """Estimate how takeover-controlled karts affect nearby observer karts.

    New telemetry includes direct counters for collisions with degraded and
    takeover-controlled karts. Spatial proximity is still used to define the
    exposure window: when a takeover kart is active, every other kart in the
    same sample is treated as an observer, and disruption is measured especially
    when the observer is within `proximity_radius` world units of the takeover
    kart.
    """
    playing = df[df["is_playing_sample"]].copy()
    if playing.empty or "takeover_active" not in playing.columns:
        return pd.DataFrame(), pd.DataFrame()

    if "sample_index" not in playing.columns:
        return pd.DataFrame(), pd.DataFrame()

    required_position_cols = ["position_x", "position_y", "position_z"]
    if any(col not in playing.columns for col in required_position_cols):
        return pd.DataFrame(), pd.DataFrame()

    playing["any_takeover_active"] = (
        playing
        .groupby(["match_key", "sample_index"])["takeover_active"]
        .transform("any")
    )

    baseline = playing[~playing["any_takeover_active"]].copy()
    baseline_rows = []
    for (match_key, kart_key), g in baseline.groupby(["match_key", "kart_key"], sort=False):
        duration = float(g["dt"].sum())
        baseline_rows.append({
            "match_key": match_key,
            "observer_kart_key": kart_key,
            "baseline_duration_s": duration,
            "baseline_avg_world_speed": g["world_speed"].mean(),
            "baseline_collision_rate": safe_ratio(sum_delta(g, "total_collisions"), duration),
            "baseline_collision_with_takeover_rate": safe_ratio(sum_delta(g, "collisions_with_takeover_karts"), duration),
            "baseline_collision_impulse_rate": safe_ratio(sum_delta(g, "total_collision_impulse"), duration),
            "baseline_stuck_rate": safe_ratio(sum_delta(g, "stuck_events"), duration),
            "baseline_possession_loss_rate": safe_ratio(sum_delta(g, "possession_losses"), duration),
            "baseline_touch_rate": safe_ratio(sum_delta(g, "meaningful_ball_touches"), duration),
            "baseline_pass_rate": safe_ratio(sum_delta(g, "successful_passes"), duration),
        })

    baseline_summary = pd.DataFrame(baseline_rows)

    takeover_cols = [
        "match_key",
        "sample_index",
        "kart_key",
        "network_object_id",
        "owner_client_id",
        "display_name",
        "team",
        "is_human",
        "position_x",
        "position_y",
        "position_z",
    ]
    takeover_cols = [col for col in takeover_cols if col in playing.columns]

    takeovers = (
        playing[playing["takeover_active"]][takeover_cols]
        .rename(columns={
            "kart_key": "takeover_kart_key",
            "network_object_id": "takeover_network_object_id",
            "owner_client_id": "takeover_owner_client_id",
            "display_name": "takeover_display_name",
            "team": "takeover_team",
            "is_human": "takeover_is_human",
            "position_x": "takeover_position_x",
            "position_y": "takeover_position_y",
            "position_z": "takeover_position_z",
        })
    )

    if takeovers.empty:
        return pd.DataFrame(), pd.DataFrame()

    exposures = playing.merge(
        takeovers,
        on=["match_key", "sample_index"],
        how="inner",
    )

    exposures = exposures[
        exposures["kart_key"].ne(exposures["takeover_kart_key"])
    ].copy()

    if exposures.empty:
        return pd.DataFrame(), pd.DataFrame()

    dx = exposures["position_x"] - exposures["takeover_position_x"]
    dy = exposures["position_y"] - exposures["takeover_position_y"]
    dz = exposures["position_z"] - exposures["takeover_position_z"]
    exposures["distance_to_takeover_kart"] = np.sqrt(dx * dx + dy * dy + dz * dz)
    exposures["is_near_takeover"] = (
        exposures["distance_to_takeover_kart"] <= proximity_radius
    )

    rows = []
    group_cols = ["match_key", "kart_key", "takeover_kart_key"]

    for _, g in exposures.groupby(group_cols, sort=False):
        g = g.sort_values(["match_time", "unity_time", "sample_index"])
        near = g[g["is_near_takeover"]]

        exposure_duration = float(g["dt"].sum())
        near_duration = float(near["dt"].sum())

        near_collision_rate = safe_ratio(sum_delta(near, "total_collisions"), near_duration)
        near_stuck_rate = safe_ratio(sum_delta(near, "stuck_events"), near_duration)
        near_possession_loss_rate = safe_ratio(sum_delta(near, "possession_losses"), near_duration)
        near_touch_rate = safe_ratio(sum_delta(near, "meaningful_ball_touches"), near_duration)
        near_pass_rate = safe_ratio(sum_delta(near, "successful_passes"), near_duration)

        rows.append({
            "match_key": first_valid(g["match_key"]),
            "match_id": first_valid(g["match_id"]),
            "run_id": first_valid(g["run_id"]),
            "model_id": first_valid(g["model_id"]),
            "scenario_id": first_valid(g["scenario_id"]),
            "experiment": first_valid(g["experiment"]),
            "session_index": first_valid(g["session_index"]),
            "observer_kart_key": first_valid(g["kart_key"]),
            "observer_network_object_id": first_valid(g["network_object_id"]),
            "observer_owner_client_id": first_valid(g["owner_client_id"]),
            "observer_display_name": first_valid(g["display_name"]),
            "observer_team": first_valid(g["team"]),
            "observer_is_human": bool(first_valid(g["is_human"])),
            "takeover_kart_key": first_valid(g["takeover_kart_key"]),
            "takeover_network_object_id": first_valid(g["takeover_network_object_id"]),
            "takeover_owner_client_id": first_valid(g["takeover_owner_client_id"]),
            "takeover_display_name": first_valid(g["takeover_display_name"]),
            "takeover_team": first_valid(g["takeover_team"]),
            "takeover_is_human": bool(first_valid(g["takeover_is_human"])),
            "same_team": first_valid(g["team"]) == first_valid(g["takeover_team"]),
            "proximity_radius": proximity_radius,
            "exposure_samples": int(len(g)),
            "exposure_duration_s": exposure_duration,
            "near_samples": int(len(near)),
            "near_duration_s": near_duration,
            "near_exposure_ratio": safe_ratio(near_duration, exposure_duration),
            "mean_distance_to_takeover": g["distance_to_takeover_kart"].mean(),
            "min_distance_to_takeover": g["distance_to_takeover_kart"].min(),
            "near_mean_distance_to_takeover": near["distance_to_takeover_kart"].mean(),
            "near_avg_world_speed": near["world_speed"].mean(),
            "near_total_collisions": sum_delta(near, "total_collisions"),
            "near_collisions_with_degraded_karts": sum_delta(near, "collisions_with_degraded_karts"),
            "near_collisions_with_takeover_karts": sum_delta(near, "collisions_with_takeover_karts"),
            "near_opponent_collisions": sum_delta(near, "opponent_collisions"),
            "near_teammate_collisions": sum_delta(near, "teammate_collisions"),
            "near_collision_impulse": sum_delta(near, "total_collision_impulse"),
            "near_stuck_events": sum_delta(near, "stuck_events"),
            "near_meaningful_ball_touches": sum_delta(near, "meaningful_ball_touches"),
            "near_successful_passes": sum_delta(near, "successful_passes"),
            "near_possession_losses": sum_delta(near, "possession_losses"),
            "near_collision_rate": near_collision_rate,
            "near_collision_impulse_rate": safe_ratio(sum_delta(near, "total_collision_impulse"), near_duration),
            "near_stuck_rate": near_stuck_rate,
            "near_possession_loss_rate": near_possession_loss_rate,
            "near_touch_rate": near_touch_rate,
            "near_pass_rate": near_pass_rate,
        })

    impact = pd.DataFrame(rows)

    if not baseline_summary.empty:
        impact = impact.merge(
            baseline_summary,
            on=["match_key", "observer_kart_key"],
            how="left",
        )
    else:
        for col in [
            "baseline_duration_s",
            "baseline_avg_world_speed",
            "baseline_collision_rate",
            "baseline_collision_with_takeover_rate",
            "baseline_collision_impulse_rate",
            "baseline_stuck_rate",
            "baseline_possession_loss_rate",
            "baseline_touch_rate",
            "baseline_pass_rate",
        ]:
            impact[col] = np.nan

    impact["speed_delta_vs_baseline"] = (
        impact["near_avg_world_speed"] - impact["baseline_avg_world_speed"]
    )
    impact["collision_rate_delta_vs_baseline"] = (
        impact["near_collision_rate"] - impact["baseline_collision_rate"]
    )
    impact["collision_with_takeover_rate_delta_vs_baseline"] = (
        safe_ratio_series(
            impact["near_collisions_with_takeover_karts"],
            impact["near_duration_s"],
        ) -
        impact["baseline_collision_with_takeover_rate"]
    )
    impact["collision_impulse_rate_delta_vs_baseline"] = (
        impact["near_collision_impulse_rate"] -
        impact["baseline_collision_impulse_rate"]
    )
    impact["stuck_rate_delta_vs_baseline"] = (
        impact["near_stuck_rate"] - impact["baseline_stuck_rate"]
    )
    impact["possession_loss_rate_delta_vs_baseline"] = (
        impact["near_possession_loss_rate"] -
        impact["baseline_possession_loss_rate"]
    )
    impact["touch_rate_delta_vs_baseline"] = (
        impact["near_touch_rate"] - impact["baseline_touch_rate"]
    )
    impact["pass_rate_delta_vs_baseline"] = (
        impact["near_pass_rate"] - impact["baseline_pass_rate"]
    )

    # Heuristic disruption index: higher means worse observer-side disruption.
    # Components remain available separately for interpretation.
    impact["raw_lateral_disruption_score"] = (
        impact["collision_rate_delta_vs_baseline"].clip(lower=0).fillna(0) +
        impact["collision_with_takeover_rate_delta_vs_baseline"].clip(lower=0).fillna(0) +
        impact["stuck_rate_delta_vs_baseline"].clip(lower=0).fillna(0) +
        impact["possession_loss_rate_delta_vs_baseline"].clip(lower=0).fillna(0) +
        (-impact["speed_delta_vs_baseline"] / 10.0).clip(lower=0).fillna(0)
    )

    summary_cols = [
        "near_duration_s",
        "near_exposure_ratio",
        "mean_distance_to_takeover",
        "min_distance_to_takeover",
        "near_total_collisions",
        "near_collisions_with_degraded_karts",
        "near_collisions_with_takeover_karts",
        "near_collision_impulse",
        "near_stuck_events",
        "near_possession_losses",
        "near_meaningful_ball_touches",
        "near_successful_passes",
        "speed_delta_vs_baseline",
        "collision_rate_delta_vs_baseline",
        "collision_with_takeover_rate_delta_vs_baseline",
        "collision_impulse_rate_delta_vs_baseline",
        "stuck_rate_delta_vs_baseline",
        "possession_loss_rate_delta_vs_baseline",
        "touch_rate_delta_vs_baseline",
        "pass_rate_delta_vs_baseline",
        "raw_lateral_disruption_score",
    ]

    impact_summary = (
        impact
        .groupby(["scenario_id", "observer_is_human", "same_team"], dropna=False)[summary_cols]
        .mean()
        .reset_index()
    )

    impact_summary.insert(
        3,
        "n_observer_takeover_pairs",
        impact
        .groupby(["scenario_id", "observer_is_human", "same_team"], dropna=False)
        .size()
        .values,
    )

    return impact, impact_summary


def summarize_feedback(feedback: pd.DataFrame) -> pd.DataFrame:
    if feedback.empty:
        return pd.DataFrame()

    group_cols = ["blind_test_id", "run_id", "model_id", "scenario_id"]
    metric_cols = [
        "kart_input_responsiveness",
        "perceived_control",
        "trajectory_coherence",
        "input_match",
        "motion_smoothness",
        "natural_corrections",
        "low_frustration",
        "performance_satisfaction",
        "subjective_qoe_mean",
        "subjective_seamlessness",
        "subjective_agency",
        "subjective_driving_qoe",
    ]

    summary = (
        feedback
        .groupby(group_cols, dropna=False)[metric_cols]
        .agg(["count", "mean", "std"])
        .reset_index()
    )

    return flatten_columns(summary)


def summarize_by_scenario(session_summary: pd.DataFrame) -> pd.DataFrame:
    group_cols = ["model_id", "scenario_id", "experiment", "is_human"]

    aggregations = {
        "kart_key": "count",
        "duration_s": "mean",
        "degraded_duration_s": "mean",
        "degraded_pct": "mean",
        "takeover_pct_total": "mean",
        "takeover_pct_when_degraded": "mean",
        "avg_forward_speed": "mean",
        "avg_world_speed": "mean",
        "max_world_speed": "mean",
        "avg_latency_ms": "mean",
        "avg_latency_ms_degraded": "mean",
        "input_drop_rate": "mean",
        "input_drop_rate_degraded": "mean",
        "team_goals": "mean",
        "team_goals_conceded": "mean",
        "goals_scored": "mean",
        "assists": "mean",
        "own_goals": "mean",
        "meaningful_ball_touches": "mean",
        "touches_per_minute": "mean",
        "ball_control_seconds": "mean",
        "successful_passes": "mean",
        "passes_received": "mean",
        "intercepted_passes": "mean",
        "possession_losses": "mean",
        "pass_success_ratio": "mean",
        "shot_attempts": "mean",
        "shots_on_target": "mean",
        "shot_on_target_ratio": "mean",
        "wall_collisions": "mean",
        "opponent_collisions": "mean",
        "teammate_collisions": "mean",
        "ball_collisions": "mean",
        "total_collisions": "mean",
        "collisions_with_degraded_karts": "mean",
        "collisions_with_takeover_karts": "mean",
        "stuck_events": "mean",
        "distance_travelled": "mean",
        "idle_seconds": "mean",
        "average_distance_to_ball": "mean",
        "takeover_activation_count": "mean",
        "takeover_active_seconds": "mean",
        "degradation_episode_count": "mean",
        "degradation_active_seconds": "mean",
        "human_ball_touches": "mean",
        "takeover_ball_touches": "mean",
        "human_successful_passes": "mean",
        "takeover_successful_passes": "mean",
        "human_goals": "mean",
        "takeover_goals": "mean",
        "human_collisions": "mean",
        "takeover_collisions": "mean",
    }

    summary = (
        session_summary
        .groupby(group_cols, dropna=False)
        .agg(aggregations)
        .reset_index()
        .rename(columns={"kart_key": "n_match_kart_sessions"})
    )

    return summary


def attach_feedback_to_sessions(session_summary: pd.DataFrame, feedback: pd.DataFrame) -> pd.DataFrame:
    if feedback.empty:
        return session_summary.copy()

    fb_cols = [
        "match_id",
        "client_id",
        "kart_input_responsiveness",
        "perceived_control",
        "trajectory_coherence",
        "input_mismatch",
        "motion_smoothness",
        "unnatural_corrections",
        "frustration",
        "performance_satisfaction",
        "input_mismatch_reversed",
        "unnatural_corrections_reversed",
        "frustration_reversed",
        "input_match",
        "natural_corrections",
        "low_frustration",
        "subjective_qoe_mean",
        "subjective_seamlessness",
        "subjective_agency",
        "subjective_driving_qoe",
        "comment",
    ]
    fb_cols = [c for c in fb_cols if c in feedback.columns]

    left = session_summary.copy()
    left["owner_client_id"] = pd.to_numeric(left["owner_client_id"], errors="coerce")

    right = feedback[fb_cols].copy()
    right["client_id"] = pd.to_numeric(right["client_id"], errors="coerce")

    return left.merge(
        right,
        left_on=["match_id", "owner_client_id"],
        right_on=["match_id", "client_id"],
        how="left",
        suffixes=("", "_feedback"),
    )


def summarize_scenario_feedback(session_with_feedback: pd.DataFrame) -> pd.DataFrame:
    feedback_cols = [
        "kart_input_responsiveness",
        "perceived_control",
        "trajectory_coherence",
        "input_match",
        "motion_smoothness",
        "natural_corrections",
        "low_frustration",
        "performance_satisfaction",
        "subjective_qoe_mean",
        "subjective_seamlessness",
        "subjective_agency",
        "subjective_driving_qoe",
    ]
    available = [c for c in feedback_cols if c in session_with_feedback.columns]
    if not available:
        return pd.DataFrame()

    human = session_with_feedback[session_with_feedback["is_human"].eq(True)].copy()
    human = human.dropna(subset=["subjective_qoe_mean"], how="all")
    if human.empty:
        return pd.DataFrame()

    summary = (
        human
        .groupby(["model_id", "scenario_id"], dropna=False)[available]
        .agg(["count", "mean", "std"])
        .reset_index()
    )

    return flatten_columns(summary)


def flatten_columns(df: pd.DataFrame) -> pd.DataFrame:
    if not isinstance(df.columns, pd.MultiIndex):
        return df

    df = df.copy()
    flattened = []

    for col in df.columns:
        parts = [str(part) for part in col if str(part) and str(part) != "nan"]
        flattened.append("_".join(parts).rstrip("_"))

    df.columns = flattened
    return df


def infer_comparison_pair(scenario_summary: pd.DataFrame) -> tuple[Optional[str], Optional[str]]:
    scenarios = set(scenario_summary["scenario_id"].dropna().astype(str).unique())
    for baseline, treatment in AUTO_COMPARISON_PAIRS:
        if baseline in scenarios and treatment in scenarios:
            return baseline, treatment
    return None, None


def compare_scenarios(
    scenario_summary: pd.DataFrame,
    baseline_scenario: Optional[str],
    treatment_scenario: Optional[str],
) -> pd.DataFrame:
    if baseline_scenario is None or treatment_scenario is None:
        baseline_scenario, treatment_scenario = infer_comparison_pair(scenario_summary)

    if baseline_scenario is None or treatment_scenario is None:
        return pd.DataFrame()

    key_cols = ["model_id", "is_human"]

    baseline = scenario_summary[scenario_summary["scenario_id"].eq(baseline_scenario)].copy()
    treatment = scenario_summary[scenario_summary["scenario_id"].eq(treatment_scenario)].copy()

    if baseline.empty or treatment.empty:
        return pd.DataFrame()

    metric_cols = [
        c for c in scenario_summary.columns
        if c not in key_cols + ["scenario_id", "experiment"]
        and pd.api.types.is_numeric_dtype(scenario_summary[c])
    ]

    merged = baseline[key_cols + metric_cols].merge(
        treatment[key_cols + metric_cols],
        on=key_cols,
        how="inner",
        suffixes=("_baseline", "_treatment"),
    )

    for metric in metric_cols:
        merged[f"{metric}_delta"] = merged[f"{metric}_treatment"] - merged[f"{metric}_baseline"]

    if "meaningful_ball_touches_delta" in merged:
        merged["touch_improvement"] = merged["meaningful_ball_touches_delta"]
    if "successful_passes_delta" in merged:
        merged["successful_pass_improvement"] = merged["successful_passes_delta"]
    if "goals_scored_delta" in merged:
        merged["goal_improvement"] = merged["goals_scored_delta"]
    if "possession_losses_delta" in merged:
        merged["possession_loss_reduction"] = -merged["possession_losses_delta"]
    if "total_collisions_delta" in merged:
        merged["collision_reduction"] = -merged["total_collisions_delta"]
    if "collisions_with_degraded_karts_delta" in merged:
        merged["collision_with_degraded_karts_reduction"] = (
            -merged["collisions_with_degraded_karts_delta"]
        )
    if "collisions_with_takeover_karts_delta" in merged:
        merged["collision_with_takeover_karts_reduction"] = (
            -merged["collisions_with_takeover_karts_delta"]
        )
    if "input_drop_rate_degraded_delta" in merged:
        merged["degraded_drop_rate_change"] = merged["input_drop_rate_degraded_delta"]

    merged.insert(0, "baseline_scenario", baseline_scenario)
    merged.insert(1, "treatment_scenario", treatment_scenario)
    return merged


def write_outputs(
    samples: pd.DataFrame,
    match_kart_summary: pd.DataFrame,
    degraded_windows: pd.DataFrame,
    takeover_windows: pd.DataFrame,
    lateral_takeover_impact: pd.DataFrame,
    lateral_takeover_impact_summary: pd.DataFrame,
    feedback_enriched: pd.DataFrame,
    feedback_summary: pd.DataFrame,
    scenario_summary: pd.DataFrame,
    scenario_feedback_summary: pd.DataFrame,
    scenario_comparison: pd.DataFrame,
    out_dir: Path,
) -> None:
    out_dir.mkdir(parents=True, exist_ok=True)
    samples.to_csv(out_dir / "all_samples_enriched.csv", index=False)
    match_kart_summary.to_csv(out_dir / "match_kart_summary.csv", index=False)
    degraded_windows.to_csv(out_dir / "degraded_window_summary.csv", index=False)
    takeover_windows.to_csv(out_dir / "takeover_window_summary.csv", index=False)
    lateral_takeover_impact.to_csv(out_dir / "lateral_takeover_impact.csv", index=False)
    lateral_takeover_impact_summary.to_csv(out_dir / "lateral_takeover_impact_summary.csv", index=False)
    feedback_enriched.to_csv(out_dir / "feedback_enriched.csv", index=False)
    feedback_summary.to_csv(out_dir / "feedback_summary.csv", index=False)
    scenario_summary.to_csv(out_dir / "scenario_summary.csv", index=False)
    scenario_feedback_summary.to_csv(out_dir / "scenario_feedback_summary.csv", index=False)
    if not scenario_comparison.empty:
        scenario_comparison.to_csv(out_dir / "scenario_comparison.csv", index=False)


def bar_plot(df: pd.DataFrame, x: str, y: str, title: str, ylabel: str, out_path: Path) -> None:
    if x not in df.columns or y not in df.columns:
        return
    plot_df = df[[x, y]].dropna()
    if plot_df.empty:
        return

    plot_df = plot_df.groupby(x, dropna=False)[y].mean().sort_values()
    plt.figure(figsize=(10, 5))
    plot_df.plot(kind="bar")
    plt.title(title)
    plt.xlabel(x)
    plt.ylabel(ylabel)
    plt.xticks(rotation=30, ha="right")
    plt.tight_layout()
    plt.savefig(out_path, dpi=160)
    plt.close()


def line_plot_score(samples: pd.DataFrame, out_dir: Path) -> None:
    chart_dir = out_dir / "charts"
    chart_dir.mkdir(parents=True, exist_ok=True)
    playing = samples[samples["is_playing_sample"]].copy()
    if playing.empty:
        return

    for match_id, g in playing.groupby("match_id", sort=False):
        g = g.dropna(subset=["match_time"]).sort_values("match_time")
        if g.empty:
            continue
        score = g.groupby("match_time", as_index=False)[["blue_score", "orange_score"]].max()
        plt.figure(figsize=(10, 5))
        plt.step(score["match_time"], score["blue_score"], label="Blue", where="post")
        plt.step(score["match_time"], score["orange_score"], label="Orange", where="post")
        plt.title(f"Score over time - {match_id}")
        plt.xlabel("Match time (s)")
        plt.ylabel("Goals")
        plt.legend()
        plt.tight_layout()
        safe_name = "".join(ch if ch.isalnum() or ch in "-_" else "_" for ch in str(match_id))
        plt.savefig(chart_dir / f"score_over_time_{safe_name}.png", dpi=160)
        plt.close()


def generate_charts(
    scenario_summary: pd.DataFrame,
    samples: pd.DataFrame,
    session_with_feedback: pd.DataFrame,
    lateral_takeover_impact_summary: pd.DataFrame,
    out_dir: Path,
) -> None:
    chart_dir = out_dir / "charts"
    chart_dir.mkdir(parents=True, exist_ok=True)

    bar_plot(scenario_summary, "scenario_id", "meaningful_ball_touches", "Meaningful ball touches", "Touches", chart_dir / "meaningful_touches_by_scenario.png")
    bar_plot(scenario_summary, "scenario_id", "successful_passes", "Successful passes", "Passes", chart_dir / "successful_passes_by_scenario.png")
    bar_plot(scenario_summary, "scenario_id", "possession_losses", "Possession losses", "Losses", chart_dir / "possession_losses_by_scenario.png")
    bar_plot(scenario_summary, "scenario_id", "goals_scored", "Goals scored", "Goals", chart_dir / "goals_by_scenario.png")
    bar_plot(scenario_summary, "scenario_id", "total_collisions", "Total collisions", "Collisions", chart_dir / "collisions_by_scenario.png")
    bar_plot(scenario_summary, "scenario_id", "collisions_with_takeover_karts", "Collisions with takeover karts", "Collisions", chart_dir / "collisions_with_takeover_karts_by_scenario.png")
    # bar_plot(scenario_summary, "scenario_id", "input_drop_rate_degraded", "Input drop rate while degraded", "Drop rate", chart_dir / "drop_rate_degraded_by_scenario.png")
    # bar_plot(scenario_summary, "scenario_id", "takeover_pct_when_degraded", "Takeover coverage while degraded", "Takeover %", chart_dir / "takeover_pct_when_degraded_by_scenario.png")

    if "subjective_qoe_mean" in session_with_feedback.columns:
        human_feedback = session_with_feedback[session_with_feedback["is_human"].eq(True)]
        bar_plot(human_feedback, "scenario_id", "subjective_qoe_mean", "Subjective QoE", "Mean rating", chart_dir / "subjective_qoe_by_scenario.png")
        bar_plot(human_feedback, "scenario_id", "subjective_seamlessness", "Subjective seamlessness", "Mean rating", chart_dir / "subjective_seamlessness_by_scenario.png")
        bar_plot(human_feedback, "scenario_id", "subjective_agency", "Subjective agency", "Mean rating", chart_dir / "subjective_agency_by_scenario.png")
        bar_plot(human_feedback, "scenario_id", "subjective_driving_qoe", "Subjective driving QoE", "Mean rating", chart_dir / "subjective_driving_qoe_by_scenario.png")
        bar_plot(human_feedback, "scenario_id", "perceived_control", "Perceived control", "Mean rating", chart_dir / "perceived_control_by_scenario.png")
        bar_plot(human_feedback, "scenario_id", "low_frustration", "Low frustration", "Mean rating", chart_dir / "low_frustration_by_scenario.png")

    if not lateral_takeover_impact_summary.empty:
        human_observers = lateral_takeover_impact_summary[
            lateral_takeover_impact_summary["observer_is_human"].eq(True)
        ]
        bar_plot(
            human_observers,
            "scenario_id",
            "raw_lateral_disruption_score",
            "Lateral takeover disruption for human observers",
            "Raw disruption score",
            chart_dir / "lateral_takeover_disruption_human_observers.png",
        )
        bar_plot(
            lateral_takeover_impact_summary,
            "scenario_id",
            "raw_lateral_disruption_score",
            "Lateral takeover disruption for all observers",
            "Raw disruption score",
            chart_dir / "lateral_takeover_disruption_all_observers.png",
        )

    # line_plot_score(samples, out_dir)


def print_report(
    match_kart_summary: pd.DataFrame,
    scenario_summary: pd.DataFrame,
    degraded_windows: pd.DataFrame,
    takeover_windows: pd.DataFrame,
    lateral_takeover_impact_summary: pd.DataFrame,
    scenario_comparison: pd.DataFrame,
) -> None:
    cols = [
        "model_id",
        "scenario_id",
        "n_match_kart_sessions",
        "degraded_pct",
        "takeover_pct_when_degraded",
        "input_drop_rate_degraded",
        "meaningful_ball_touches",
        "successful_passes",
        "possession_losses",
        "goals_scored",
        "assists",
        "shot_attempts",
        "total_collisions",
        "collisions_with_degraded_karts",
        "collisions_with_takeover_karts",
        "stuck_events",
    ]
    cols = [c for c in cols if c in scenario_summary.columns]

    print("\n=== Football scenario summary ===")
    if scenario_summary.empty:
        print("No scenario summary available.")
    else:
        print(scenario_summary[cols].sort_values(["model_id", "scenario_id"]).to_string(index=False))

    print("\n=== Degraded windows ===")
    if degraded_windows.empty:
        print("No degraded windows found.")
    else:
        show_cols = [
            "scenario_id",
            "session_index",
            "display_name",
            "start_match_time",
            "end_match_time",
            "duration_s",
            "takeover_pct",
            "meaningful_ball_touches",
            "successful_passes",
            "goals_scored",
            "total_collisions",
            "collisions_with_takeover_karts",
        ]
        show_cols = [c for c in show_cols if c in degraded_windows.columns]
        print(degraded_windows[show_cols].to_string(index=False))

    if not takeover_windows.empty:
        print("\n=== Takeover windows ===")
        show_cols = [
            "scenario_id",
            "session_index",
            "display_name",
            "start_match_time",
            "end_match_time",
            "duration_s",
            "meaningful_ball_touches",
            "successful_passes",
            "goals_scored",
            "total_collisions",
            "collisions_with_takeover_karts",
        ]
        show_cols = [c for c in show_cols if c in takeover_windows.columns]
        print(takeover_windows[show_cols].to_string(index=False))

    if not lateral_takeover_impact_summary.empty:
        print("\n=== Lateral takeover impact ===")
        show_cols = [
            "scenario_id",
            "observer_is_human",
            "same_team",
            "n_observer_takeover_pairs",
            "near_duration_s",
            "near_exposure_ratio",
            "speed_delta_vs_baseline",
            "collision_rate_delta_vs_baseline",
            "collision_with_takeover_rate_delta_vs_baseline",
            "stuck_rate_delta_vs_baseline",
            "possession_loss_rate_delta_vs_baseline",
            "raw_lateral_disruption_score",
        ]
        show_cols = [
            c for c in show_cols
            if c in lateral_takeover_impact_summary.columns
        ]
        print(lateral_takeover_impact_summary[show_cols].to_string(index=False))

    if not scenario_comparison.empty:
        print("\n=== Pairwise comparison: positive means treatment improved ===")
        show_cols = [
            "baseline_scenario",
            "treatment_scenario",
            "model_id",
            "touch_improvement",
            "successful_pass_improvement",
            "goal_improvement",
            "possession_loss_reduction",
            "collision_reduction",
            "collision_with_degraded_karts_reduction",
            "collision_with_takeover_karts_reduction",
            "degraded_drop_rate_change",
        ]
        show_cols = [c for c in show_cols if c in scenario_comparison.columns]
        print(scenario_comparison[show_cols].to_string(index=False))

    print("\nInterpretation notes:")
    print("- Passes are operational: same-team next distinct touch, >= 2m ball travel, <= 5s.")
    print("- Possession losses/interceptions happen when the next distinct touch is by the opponent.")
    print("- Human/takeover split columns separate who produced touches, passes, goals, and collisions.")
    print("- Feedback negative items are reversed as input_match, natural_corrections, and low_frustration.")


def parse_args() -> argparse.Namespace:
    project_root = Path(__file__).resolve().parents[1]
    default_results = project_root / "results"

    parser = argparse.ArgumentParser(description="Analyze KartFootball Football telemetry CSV logs.")
    parser.add_argument(
        "--log-dir",
        type=Path,
        default=default_results / "ServerSideCSVs",
        help="Folder containing FootballCsvLogger .csv files.",
    )
    parser.add_argument(
        "--feedback-dir",
        type=Path,
        default=default_results / "HumanFeedbackCSVs",
        help="Folder containing human feedback .csv files.",
    )
    parser.add_argument(
        "--out-dir",
        type=Path,
        default=default_results / "Analysis",
        help="Folder where analysis CSVs and charts will be written.",
    )
    parser.add_argument(
        "--baseline-scenario",
        default=None,
        help="Scenario used as baseline in pairwise comparison.",
    )
    parser.add_argument(
        "--treatment-scenario",
        default=None,
        help="Scenario compared against baseline.",
    )
    parser.add_argument(
        "--include-ai",
        action="store_true",
        help="By default only is_human == 1 rows are analyzed. Use this to include bots.",
    )
    parser.add_argument(
        "--no-feedback",
        action="store_true",
        help="Skip feedback CSV loading/merging.",
    )
    parser.add_argument(
        "--takeover-proximity-radius",
        type=float,
        default=12.0,
        help=(
            "World-space distance used to treat an observer kart as close to "
            "a takeover-controlled kart in lateral impact analysis."
        ),
    )
    return parser.parse_args()


def main() -> int:
    args = parse_args()

    try:
        samples_raw = read_csv_folder(args.log_dir, "telemetry")
        samples_all = clean_samples(samples_raw, human_only=False)
        if args.include_ai:
            samples = samples_all.copy()
        else:
            samples = samples_all[samples_all["is_human"].eq(True)].copy()
            if samples.empty:
                raise RuntimeError(
                    "After filtering is_human == 1, no rows remained. "
                    "Use --include-ai to include bots."
                )

        match_kart_summary = summarize_match_karts(samples)
        degraded_windows = summarize_state_windows(samples, "is_degraded", "degraded")
        takeover_windows = summarize_state_windows(samples, "takeover_active", "takeover")
        lateral_takeover_impact, lateral_takeover_impact_summary = (
            summarize_lateral_takeover_impact(
                samples_all,
                proximity_radius=args.takeover_proximity_radius,
            )
        )
        scenario_summary = summarize_by_scenario(match_kart_summary)
        scenario_comparison = compare_scenarios(
            scenario_summary,
            baseline_scenario=args.baseline_scenario,
            treatment_scenario=args.treatment_scenario,
        )

        if args.no_feedback:
            feedback = pd.DataFrame()
        else:
            try:
                feedback = clean_feedback(read_csv_folder(args.feedback_dir, "feedback"))
            except FileNotFoundError as exc:
                print(f"[WARN] {exc}. Continuing without feedback.", file=sys.stderr)
                feedback = pd.DataFrame()

        session_with_feedback = attach_feedback_to_sessions(match_kart_summary, feedback)
        feedback_summary = summarize_feedback(feedback) if not feedback.empty else pd.DataFrame()
        scenario_feedback_summary = summarize_scenario_feedback(session_with_feedback)

        write_outputs(
            samples=samples,
            match_kart_summary=session_with_feedback,
            degraded_windows=degraded_windows,
            takeover_windows=takeover_windows,
            lateral_takeover_impact=lateral_takeover_impact,
            lateral_takeover_impact_summary=lateral_takeover_impact_summary,
            feedback_enriched=feedback,
            feedback_summary=feedback_summary,
            scenario_summary=scenario_summary,
            scenario_feedback_summary=scenario_feedback_summary,
            scenario_comparison=scenario_comparison,
            out_dir=args.out_dir,
        )

        generate_charts(
            scenario_summary=scenario_summary,
            samples=samples,
            session_with_feedback=session_with_feedback,
            lateral_takeover_impact_summary=lateral_takeover_impact_summary,
            out_dir=args.out_dir,
        )

        print_report(
            match_kart_summary=session_with_feedback,
            scenario_summary=scenario_summary,
            degraded_windows=degraded_windows,
            takeover_windows=takeover_windows,
            lateral_takeover_impact_summary=lateral_takeover_impact_summary,
            scenario_comparison=scenario_comparison,
        )

        print(f"\nAnalysis written to: {args.out_dir.resolve()}")
        return 0

    except Exception as exc:
        print(f"[ERROR] {exc}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())



# run with 
# python Metrics\analyze_football_logs.py `
#   --log-dir "\\192.168.1.11\FootballResults\ServerSideCSVs" `
#   --feedback-dir "\\192.168.1.11\FootballResults\HumanFeedbackCSVs" `
#   --out-dir ".\results\Analysis"
