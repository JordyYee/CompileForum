/* 閒置自動登出：計時在瀏覽器進行，不增加主機負擔。網頁已關閉時，由登入 Cookie 的有效時間把關。 */
(function () {
  'use strict';

  var element = document.getElementById('idleModal');
  var MINUTE = 60000;
  var IDLE = Number(element.dataset.idleMinutes) * MINUTE;
  var WARNING = 5 * MINUTE;
  var KEEP_ALIVE = 5 * MINUTE;
  var KEY = 'forum-last-active'; // 只記錄時間，讓同時開啟的分頁一起計時；不放任何登入資訊

  var modal = new bootstrap.Modal(element, { backdrop: 'static', keyboard: false });
  var lastActive = 0;
  var lastContact = Date.now();
  var warning = false;
  var leaving = false;

  // 停用瀏覽器儲存空間時，每個分頁各自計時
  function readShared() { try { return Number(localStorage.getItem(KEY)) || 0; } catch (e) { return 0; } }
  function writeShared(time) { try { localStorage.setItem(KEY, String(time)); } catch (e) { /* 略過 */ } }

  function idleTime() {
    var now = Date.now();
    // 電腦時間被往回調時，儲存的時間可能比現在晚
    return now - Math.max(lastActive, Math.min(readShared(), now));
  }

  function markActive() {
    lastActive = Date.now();
    writeShared(lastActive);
  }

  function setWarning(visible) {
    if (visible) {
      var deadline = new Date(Date.now() + IDLE - idleTime());
      element.querySelector('[data-idle-deadline]').textContent =
        String(deadline.getHours()).padStart(2, '0') + ':' + String(deadline.getMinutes()).padStart(2, '0');
    }
    if (visible === warning) { return; }
    warning = visible;
    if (visible) { modal.show(); } else { modal.hide(); }
  }

  /** 打字時沒有送出任何要求，需要通知主機延長登入時間 */
  function keepAlive() {
    lastContact = Date.now();
    return fetch('/Account/KeepAlive', { cache: 'no-store', headers: { 'X-Requested-With': 'XMLHttpRequest' } });
  }

  function onActivity() {
    // 已經逾時或正在提醒時，不因為碰到滑鼠或鍵盤就延長，要按「繼續使用」
    if (leaving || warning || !check()) { return; }
    if (Date.now() - lastActive > 1000) { markActive(); }
    if (Date.now() - lastContact > KEEP_ALIVE) { keepAlive().catch(function () { }); }
  }

  function logout() {
    if (leaving) { return; }
    leaving = true;
    fetch('/Account/Logout', {
      method: 'POST',
      headers: { 'X-CSRF-TOKEN': Forum.csrfToken(), 'X-Requested-With': 'XMLHttpRequest' },
      body: new URLSearchParams({ idle: 'true' })
    }).then(function () {
      Forum.markClean(); // 不顯示「離開網頁」的詢問，否則畫面會停在原處
      location.replace('/Account/Login?idle=true');
    }).catch(function () {
      leaving = false; // 連線中斷（例如電腦剛從睡眠恢復），下次檢查時再試
    });
  }

  /** @returns 是否仍在可使用的時間內，而且不需要提醒 */
  function check() {
    if (leaving) { return false; }
    var left = IDLE - idleTime();
    if (left <= 0) { logout(); return false; }
    setWarning(left <= WARNING); // 在其他分頁繼續使用時，這裡的提醒會自動關閉
    return !warning;
  }

  document.getElementById('idleContinue').addEventListener('click', function () {
    if (leaving) { return; }
    if (idleTime() >= IDLE) { logout(); return; }
    markActive();
    setWarning(false);
    keepAlive().then(function (response) {
      if (response.status === 401) { location.assign('/Account/Login'); }
    }).catch(function () { });
  });

  ['keydown', 'pointerdown', 'wheel', 'scroll', 'input'].forEach(function (name) {
    document.addEventListener(name, onActivity, { capture: true, passive: true });
  });
  // 背景分頁與睡眠中的電腦會暫停計時，回到畫面時立即檢查
  document.addEventListener('visibilitychange', function () { if (!document.hidden) { check(); } });
  window.addEventListener('pageshow', function (event) { if (event.persisted) { check(); } });
  setInterval(check, 10000);

  Forum.keepActive = onActivity;
  markActive();
})();
