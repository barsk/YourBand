@echo off
rem Renders promo.html to yourband-promo.png and promo-sv.html to yourband-promo-sv.png (1920 x 1080) with Edge in headless mode.
set HERE=%~dp0
"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe" --headless=new --disable-gpu --hide-scrollbars --force-device-scale-factor=1 --window-size=1920,1080 --user-data-dir="%TEMP%\yourband-promo-edge" --screenshot="%HERE%yourband-promo.png" "%HERE%promo.html"
"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe" --headless=new --disable-gpu --hide-scrollbars --force-device-scale-factor=1 --window-size=1920,1080 --user-data-dir="%TEMP%\yourband-promo-edge" --screenshot="%HERE%yourband-promo-sv.png" "%HERE%promo-sv.html"
