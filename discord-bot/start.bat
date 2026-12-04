@echo off
title Spectral Map speedrun bot
cd /d "%~dp0"
set PY=
where py >nul 2>nul && set PY=py -3
if not defined PY where python >nul 2>nul && set PY=python
if not defined PY if exist "%USERPROFILE%\Miniconda3\python.exe" set PY="%USERPROFILE%\Miniconda3\python.exe"
if not defined PY (
  echo Python isn't installed. Get it from https://www.python.org/downloads/ and tick "Add python.exe to PATH" while installing.
  pause
  exit /b
)
if not exist .venv\Scripts\python.exe (
  echo First start: setting things up, this takes a minute...
  %PY% -m venv .venv
  .venv\Scripts\python -m pip install --upgrade pip >nul
  .venv\Scripts\python -m pip install -r requirements.txt
)
if not exist config.json (
  copy config.example.json config.json >nul
  echo Paste your bot token into config.json, save it, then run start.bat again.
  notepad config.json
  pause
  exit /b
)
echo Starting the bot. Keep this window open while the bot should be online.
.venv\Scripts\python bot.py
pause
