"""Converts the chosen clips of the Clutch Assets "200 Free RPG Sounds" pack to content/sounds/<cue>.ogg (COS-101).

The pack lives outside the repo (default D:/dev/asset-sources/150+ Free RPG Sounds/150+ Free RPG Sounds).
Each clip is trimmed of leading and trailing silence, mixed to mono (FMOD 3D needs mono) and written as
44.1 kHz Ogg Vorbis. Credits: CREDITS.md at the repo root.
Usage: python tools/sounds/build_sounds.py [pack_dir] [--only cue,cue]   (--only rebuilds just those cues)
"""
import glob
import os
import subprocess
import sys

ARGS = sys.argv[1:]
ONLY = None
if "--only" in ARGS:
    _i = ARGS.index("--only")
    ONLY = set(ARGS[_i + 1].split(","))
    del ARGS[_i:_i + 2]
PACK = ARGS[0] if ARGS else r"D:/dev/asset-sources/150+ Free RPG Sounds/150+ Free RPG Sounds"
OUT = os.path.join(os.path.dirname(__file__), "..", "..", "content", "sounds")

# cue id -> (file name prefix in the pack, max seconds or None)
CLIPS = {
    "level_up": ("Level_up_–_Magical_a_#1", None),
    "drop_low": ("Coin_pickup_–_Single_#2", 1.5),
    "drop_mid": ("Rune_activate_–_Anci_#2", None),
    "drop_high": ("Blessing_applied_–_L_#1", None),
    "drop_top": ("Achievement_unlock_–_#1", None),
    "pickup": ("Item_pickup_–_Soft_c_#1", None),
    "perk_bought": ("Quest_accepted_–_Pos_#1", None),
    "craft": ("Equip_weapon_–_Weapo_#1", None),
    "ui_click": ("Button_click_–_Clean_#2", None),
    "ui_open": ("Inventory_open_–_UI__#1", None),
    "cast_fire": ("Fire_spell_cast_–_Ma_#1", None),
    "impact_fire": ("Fire_spell_impact_–__#1", None),
    "cast_ice": ("Ice_spell_cast_–_Col_#1", 2.5),
    "impact_ice": ("Ice_impact_–_Ice_sha_#1", None),
    "cast_lightning": ("Lightning_cast_–_Ele_#1", None),
    "cast_projectile": ("Magic_projectile_lau_#1", None),
    "cast_buff": ("Buff_spell_–_Magical_#1", None),
    "cast_debuff": ("Debuff_spell_–_Dark__#1", None),
    "cast_warp": ("Rune_activate_–_Anci_#4", None),
    "cast_physical": ("Heavy_weapon_whoosh,_#3", None),
    "impact_metal": ("Shield_block_–_Metal_#1", None),
    # weapon types (COS-93)
    "swing_blade": ("Sword_swing_–_Fast_m_#4", None),
    "swing_heavy": ("Heavy_weapon_whoosh,_#4", None),
    "hit_blade": ("Sword_hit_flesh_–_Me_#1", None),
    "hit_heavy": ("Axe_hit_armor_–_Deep_#1", None),
    "bow_shot": ("Bow_and_arrow_shot_–_#3", None),
    "trap_set": ("Lever_pull_–_Mechani_#1", None),
    "loop_wind": ("Forest_ambience_–_Wi_#1", None),
    "loop_fire": ("Torch_fire_–_Small_f_#1", None),
}

LOOPS = {"loop_wind", "loop_fire"}

# Cues mixed from several layers (COS-220): cue id -> (inputs, ffmpeg filter graph ending in [out]). An input is a pack
# clip prefix, or "lavfi:<source>" for a generated signal (noise, a sine): the pack has fire but no rumble or boom.
MIXED = {
    # Starfall's fall, 3 s: fire and a slowed whoosh over a low rumble, swelling to the moment of impact.
    "starfall_fall": (
        ["Campfire_–_Medium_fi_#1", "Heavy_weapon_whoosh,_#4", "lavfi:anoisesrc=color=brown:duration=3:sample_rate=44100:seed=7"],
        "[0:a]aresample=44100,asetrate=44100*0.5,aresample=44100,apad=whole_dur=3,atrim=0:3,lowpass=f=1800[fire];"
        "[1:a]aresample=44100,asetrate=44100*0.45,aresample=44100,adelay=1500,apad=whole_dur=3,atrim=0:3[whoosh];"
        "[2:a]highpass=f=50,lowpass=f=700[rumble];"
        "[fire][whoosh][rumble]amix=inputs=3:normalize=0:weights='1.2 0.9 2.2',"
        "volume='0.08+0.92*pow(t/3,2.2)':eval=frame,afade=t=out:st=2.92:d=0.08,alimiter=limit=0.95[out]"),
    # Starfall's impact: a sharp crack, a deep thump and a long rumbling tail under a slowed fire burst.
    "starfall_impact": (
        ["Fire_spell_impact_–__#2", "lavfi:sine=frequency=42:duration=2.2:sample_rate=44100",
         "lavfi:anoisesrc=color=brown:duration=3.2:sample_rate=44100:seed=3", "lavfi:anoisesrc=color=white:duration=0.4:sample_rate=44100:seed=5"],
        "[0:a]aresample=44100,asetrate=44100*0.55,aresample=44100,apad=whole_dur=3.2,atrim=0:3.2[fire];"
        "[1:a]volume='exp(-2.6*t)':eval=frame,apad=whole_dur=3.2[sub];"
        "[2:a]lowpass=f=420,volume='exp(-1.7*t)':eval=frame[tail];"
        "[3:a]highpass=f=1200,volume='exp(-18*t)':eval=frame,apad=whole_dur=3.2[crack];"
        "[fire][sub][tail][crack]amix=inputs=4:normalize=0:weights='1.3 1.6 2.6 0.5',afade=t=out:st=2.7:d=0.5,alimiter=limit=0.95[out]"),
    # Tempest's thunder (COS-221), all generated: a sharp crack, a rolling tail and a low thump.
    "tempest_thunder": (
        ["lavfi:anoisesrc=color=white:duration=0.5:sample_rate=44100:seed=11",
         "lavfi:anoisesrc=color=brown:duration=2.4:sample_rate=44100:seed=13", "lavfi:sine=frequency=55:duration=1.2:sample_rate=44100"],
        "[0:a]highpass=f=900,volume='exp(-14*t)':eval=frame,apad=whole_dur=2.4[crack];"
        "[1:a]lowpass=f=380,volume='(0.35+0.65*exp(-6*t))*exp(-1.6*t)':eval=frame[roll];"
        "[2:a]volume='exp(-4*t)':eval=frame,apad=whole_dur=2.4[sub];"
        "[crack][roll][sub]amix=inputs=3:normalize=0:weights='0.9 2.6 1.2',afade=t=out:st=1.9:d=0.5,alimiter=limit=0.95[out]"),
}


def clip(prefix, cue):
    found = sorted(glob.glob(os.path.join(PACK, glob.escape(prefix) + "*.mp3")))
    if not found:
        sys.exit(f"missing clip for {cue}: {prefix}")
    return found[0]


def main():
    os.makedirs(OUT, exist_ok=True)
    for cue, (prefix, max_s) in CLIPS.items():
        if ONLY and cue not in ONLY:
            continue
        found = [clip(prefix, cue)]
        # Loops keep their full length so the seam stays where the recording has it.
        trim = [] if cue in LOOPS else ["-af", "silenceremove=start_periods=1:start_threshold=-55dB,areverse,silenceremove=start_periods=1:start_threshold=-55dB,areverse"]
        cut = ["-t", str(max_s)] if max_s else []
        dst = os.path.join(OUT, cue + ".ogg")
        subprocess.run(["ffmpeg", "-v", "error", "-y", "-i", found[0], *trim, *cut, "-ac", "1", "-ar", "44100",
                        "-c:a", "libvorbis", "-q:a", "3", dst], check=True)
        print(f"{cue:16} <- {os.path.basename(found[0])} ({os.path.getsize(dst) // 1024} KB)")
    for cue, (inputs, graph) in MIXED.items():
        if ONLY and cue not in ONLY:
            continue
        args = []
        for i in inputs:
            args += ["-f", "lavfi", "-i", i[6:]] if i.startswith("lavfi:") else ["-i", clip(i, cue)]
        dst = os.path.join(OUT, cue + ".ogg")
        subprocess.run(["ffmpeg", "-v", "error", "-y", *args, "-filter_complex", graph, "-map", "[out]", "-ac", "1", "-ar", "44100",
                        "-c:a", "libvorbis", "-q:a", "3", dst], check=True)
        print(f"{cue:16} <- {len(inputs)} layers ({os.path.getsize(dst) // 1024} KB)")


if __name__ == "__main__":
    main()
