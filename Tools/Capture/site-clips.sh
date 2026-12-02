#!/bin/bash
# The site's three slime hover clips (violet, density grey, blue), cut to the site's "Desk clips" format
# (clarkipeng.github.io AGENTS.md: 1200x800, 30 fps, 5 to 12 s, at most 2 MB, calm first and last half second).
# One command that resumes where it stopped: renders a clip's 16 s PNG masters with the Cinematic player (real simulation,
# LiveCapture) only when they are missing or incomplete, building the player first if there is none, then cuts every clip.
# Runs in WSL on the Windows machine that has Unity; every heavy step enters the lab's queue (~/.agentworld/bin/heavy).
# Usage: Tools/Capture/site-clips.sh [out dir]   (default Tools/Capture/out)
set -euo pipefail; shopt -s nullglob
REPO=$(cd "$(dirname "$0")/../.." && pwd)
OUT=$(mkdir -p "${1:-$REPO/Tools/Capture/out}" && cd "${1:-$REPO/Tools/Capture/out}" && pwd)
WORK=${SLIME_WORK:-/mnt/c/agentworld/slime-cover}   # Windows-side folder for the Unity project copy, player and masters
UNITY=${UNITY:-/mnt/c/Program Files/Unity/Hub/Editor/2022.3.62f3/Editor/Unity.exe}
HEAVY=~/.agentworld/bin/heavy
win() { wslpath -w "$1"; }

# Each clip: site file name, masters folder, player arguments. All grow from an empty stage (every agent spawns at the centre).
FPS=60; SECONDS_=16
O="-scene Cinematic -fixedStep -fps $FPS -seconds $SECONDS_ -size 2400x1600 -speed 1.75 -ramp 3,1"
CLIPS=(
  "slime-violet.mp4|L5_violet|-seed 5 -sim spawnMode=Point -orbit 60,0,10,3.6,17 -look focusOffset=-0.4;aperture=0.05"
  "slime-grey-density.mp4|V_grey_density03|-seed 5 -sim spawnMode=Point -orbit 60,0,10,3.6,17 -look focusOffset=-0.4;aperture=0.05;lightColor=1,1,1;densityColor=0.3;primaryColor=0,0,0;secondaryColor=0.85,0.85,0.85"
  "slime-blue.mp4|L4_blue|-seed 7 -sim spawnMode=Point;speciesSetting.sensorAngleSpacing=35 -orbit 110,0,5,4.8,17 -look primaryColor=0,1,0;secondaryColor=0,0,1;lightColor=0.54,0.54,0.54"
)
FRAMES=$((FPS * SECONDS_))

build() {
  mkdir -p "$WORK/project"
  rsync -a --delete "$REPO"/{Assets,Packages,ProjectSettings} "$WORK/project/"
  "$HEAVY" --ram 8G timeout 3000 /mnt/c/Windows/System32/cmd.exe /c start "" /belownormal /wait /b "$(win "$UNITY")" -batchmode -quit \
    -projectPath "$(win "$WORK/project")" -executeMethod CinematicBuild.Build -buildPath "$(win "$WORK/player")\\Slime.exe" -logFile "$(win "$WORK")\\build.log" > /dev/null 2>&1 \
    || { echo "FAILED build: exit $?, see $WORK/build.log"; exit 1; }
}

render() {  # render <masters folder> <player args...>
  local name=$1; shift
  [ -f "$WORK/player/Slime.exe" ] || build
  rm -rf "$WORK/live/$name"
  "$HEAVY" --vram 2G --ram 4G timeout 3600 /mnt/c/Windows/System32/cmd.exe /c start "" /belownormal /wait /b "$(win "$WORK/player")\\Slime.exe" \
    -batchmode -capture "$(win "$WORK/live")\\$name" "$@" -logFile "$(win "$WORK")\\live-$name.log" > /dev/null 2>&1 < /dev/null \
    || { echo "FAILED render $name: exit $?, see $WORK/live-$name.log"; return 1; }
}

frames() { local f=("$1"/frame_*.png); echo ${#f[@]}; }  # nullglob: a folder not rendered yet counts 0

# The cut: the 16 s growth at 1.5x speed (10.7 s at 30 fps), after a half-second hold on the empty stage; at the end the finished
# ball holds 0.25 s and dissolves over 0.25 s back into the empty stage, so the hover loop never hard-cuts.
cut() {  # cut <masters dir> <out file>
  local m=$1 out=$2 hold=0.5 end=0.25 x=0.25 speed=1.5
  local len; len=$(echo "$hold + $FRAMES / $FPS / $speed + $end" | bc -l)
  local first="scale=1200:800:flags=lanczos,setsar=1,fps=30,format=yuv420p"
  "$HEAVY" --ram 2G nice -n 10 ffmpeg -xerror -y -loglevel error -framerate $FPS -i "$m/frame_%05d.png" -loop 1 -framerate 30 -t $x -i "$m/frame_00000.png" -filter_complex \
    "[0:v]scale=1200:800:flags=lanczos,setsar=1,setpts=PTS/$speed,fps=30,format=yuv420p,tpad=start_mode=clone:start_duration=$hold:stop_mode=clone:stop_duration=$end[a];[1:v]$first[b];[a][b]xfade=transition=fade:duration=$x:offset=$(echo "$len - $x" | bc -l),format=yuv420p,setparams=color_primaries=bt709:color_trc=bt709[v]" \
    -map "[v]" -an -c:v libx264 -profile:v high -preset slow -crf 23 -maxrate 2M -bufsize 4M -colorspace bt709 -color_primaries bt709 -color_trc bt709 -color_range tv -movflags +faststart "$out"
}

fail=0
for c in "${CLIPS[@]}"; do
  IFS='|' read -r file name args <<< "$c"
  read -ra argv <<< "$O $args"   # the ; lists hold no spaces
  [ "$(frames "$WORK/live/$name")" -ge $FRAMES ] || render "$name" "${argv[@]}" || { fail=1; continue; }
  got=$(frames "$WORK/live/$name"); [ "$got" -ge $FRAMES ] || { echo "FAILED $name: $got of $FRAMES masters, see $WORK/live-$name.log"; fail=1; continue; }
  { [ -s "$OUT/$file" ] && [ "$OUT/$file" -nt "$0" ]; } || cut "$WORK/live/$name" "$OUT/$file" || { echo "FAILED $file: ffmpeg"; rm -f "$OUT/$file"; fail=1; continue; }
  # the site's check-clips.mjs is the full format check, this one catches an oversized cut (-xerror makes a read error fail ffmpeg; peak 1.2 GB measured, so 2G is claimed)
  read -r dur size < <(ffprobe -v error -show_entries format=duration,size -of csv=p=0 "$OUT/$file" | tr ',' ' ')
  echo "$file: ${dur} s, ${size} bytes"
  if (( $(echo "$dur < 5 || $dur > 12" | bc) )) || [ "$size" -gt 2000000 ]; then echo "FAILED $file: outside 5 to 12 s or over 2 MB"; rm -f "$OUT/$file"; fail=1; fi
done
exit $fail
