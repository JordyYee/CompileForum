/* 全站共用：確認視窗、清單篩選、複製、離開前提醒、避免重複送出 */
(function () {
  'use strict';

  var dirty = false;
  var leaving = false;

  function initConfirm() {
    var element = document.getElementById('confirmModal');
    if (!element) { return; }
    var modal = new bootstrap.Modal(element);
    var button = document.getElementById('confirmButton');
    var pending = null;

    document.addEventListener('submit', function (event) {
      var form = event.target;
      if (!form.dataset.confirm || form === pending) { return; }
      event.preventDefault();
      event.stopImmediatePropagation();
      document.getElementById('confirmTitle').textContent = form.dataset.confirm;
      document.getElementById('confirmMessage').textContent = form.dataset.confirmMessage;
      button.textContent = form.dataset.confirmButton;
      button.onclick = function () {
        pending = form;
        modal.hide();
        form.requestSubmit();
      };
      modal.show();
    }, true);
  }

  function initSubmitOnce() {
    document.addEventListener('submit', function (event) {
      if (event.defaultPrevented || event.target.method !== 'post') { return; }
      leaving = true;
      event.target.querySelectorAll('button[type="submit"]').forEach(function (button) {
        // 延後停用，送出的資料才不會受影響
        setTimeout(function () { button.disabled = true; }, 0);
      });
    });
    // 按「上一頁」回來時恢復按鈕
    window.addEventListener('pageshow', function (event) {
      if (!event.persisted) { return; }
      leaving = false;
      document.querySelectorAll('button[type="submit"]:disabled').forEach(function (button) { button.disabled = false; });
    });
  }

  function initUnsavedWarning() {
    document.querySelectorAll('form[data-warn-unsaved]').forEach(function (form) {
      form.addEventListener('input', function () { dirty = true; });
    });
    // 下載附件不會離開頁面，不需要提醒
    document.addEventListener('click', function (event) {
      if (!event.target.closest('a[href^="/Files/"]')) { return; }
      leaving = true;
      setTimeout(function () { leaving = false; }, 1000);
    });
    window.addEventListener('beforeunload', function (event) {
      if (dirty && !leaving) { event.preventDefault(); }
    });
  }

  /* 主題列表：記住目前的頁碼、搜尋與排序，讓主題內容頁可以回到原本的位置 */
  function initTopicReturn() {
    var list = document.querySelector('[data-topic-list]');
    if (list) {
      store('topics-' + list.dataset.topicList, location.search);
      // 瀏覽器按「上一頁」會直接顯示離開前的舊畫面，重新載入才會更新已讀狀態
      window.addEventListener('pageshow', function (event) {
        if (event.persisted) { location.reload(); }
      });
    }
    document.querySelectorAll('[data-topic-back]').forEach(function (link) {
      var search = read('topics-' + link.dataset.topicBack);
      // 只換查詢字串，網址的路徑固定由伺服器產生
      if (search) { link.search = search; }
    });
  }

  // 停用瀏覽器儲存空間時會丟例外，此時回到列表第 1 頁即可
  function store(key, value) { try { sessionStorage.setItem(key, value); } catch (e) { /* 略過 */ } }
  function read(key) { try { return sessionStorage.getItem(key); } catch (e) { return null; } }

  function initFilters() {
    document.querySelectorAll('[data-filter-target]').forEach(function (input) {
      var list = document.querySelector(input.dataset.filterTarget);
      input.addEventListener('input', function () {
        var text = input.value.trim().toLowerCase();
        list.querySelectorAll('[data-filter-text]').forEach(function (item) {
          item.hidden = text !== '' && item.dataset.filterText.toLowerCase().indexOf(text) === -1;
        });
      });
    });
    var active = document.querySelector('#groupNav .active');
    if (active) { active.scrollIntoView({ block: 'nearest' }); }
  }

  function initCopy() {
    document.querySelectorAll('[data-copy]').forEach(function (button) {
      button.addEventListener('click', async function () {
        var source = document.querySelector(button.dataset.copy);
        var original = button.textContent;
        try {
          await navigator.clipboard.writeText(source.value);
          button.textContent = '已複製';
        } catch {
          source.select();
          button.textContent = '請按 Ctrl+C 複製';
        }
        setTimeout(function () { button.textContent = original; }, 2000);
      });
    });
  }

  function initAutoSubmit() {
    document.querySelectorAll('select[data-auto-submit]').forEach(function (select) {
      select.addEventListener('change', function () { select.form.requestSubmit(); });
    });
  }

  window.Forum = {
    markDirty: function () { dirty = true; },
    markClean: function () { dirty = false; },
    csrfToken: function () { return document.querySelector('meta[name="csrf-token"]').content; },
    formatSize: function (bytes) {
      if (bytes >= 1048576) { return (bytes / 1048576).toFixed(1) + ' MB'; }
      return bytes >= 1024 ? Math.round(bytes / 1024) + ' KB' : bytes + ' B';
    }
  };

  initConfirm();
  initSubmitOnce();
  initUnsavedWarning();
  initTopicReturn();
  initFilters();
  initCopy();
  initAutoSubmit();
})();
