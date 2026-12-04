@echo off
title Spectral Map speedrun bot
cd /d "%~dp0"
where py >nul 2>nul
if errorlevel 1 (
  echo Python isn't installed. Get it from https://www.python.org/downloads/ and tick "Add python.exe to PATH" while installing.
  pause
  exit /b
)
if not exist .venv (
  echo First start: setting things up, this takes a minute...
  py -3 -m venv .venv
  .venv\Scripts\python -m pip install --upgrade pip >nul
  .venv\Scripts\python -m pip install -r requirements.txt
)
if not exist config.json (
  copy config.example.json config.json >nul
  echo.
  echo Paste your bot token into config.json (it opens now), save it, close Notepad, then run start.bat again.
  notepad config.json
  pause
  exit /b
)
echo Starting the bot. Keep this window open while the bot should be online.
.venv\Scripts\python bot.py
pause
