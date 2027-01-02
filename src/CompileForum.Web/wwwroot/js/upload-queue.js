/* 檔案上傳佇列：每個檔案各自上傳、各自回報進度，同時最多三個。發帖頁與批次上傳頁共用。 */
(function () {
  'use strict';

  var MAX_PARALLEL = 3;

  function errorMessage(xhr) {
    if (xhr.status === 401 || xhr.status === 403) { return '登入已逾時，請在新分頁重新登入後再按「重新上傳」。'; }
    if (xhr.status === 413) { return '檔案超過大小上限。'; }
    if (xhr.status === 429) { return '上傳太頻繁，請稍候一分鐘再試。'; }
    try { return JSON.parse(xhr.responseText).error || '上傳失敗，請重試。'; } catch { return '上傳失敗，請重試。'; }
  }

  function createQueue() {
    var waiting = [];
    var running = 0;

    function next() {
      while (running < MAX_PARALLEL && waiting.length > 0) { start(waiting.shift()); }
    }

    function start(job) {
      if (job.cancelled) { return; }
      running++;
      var xhr = new XMLHttpRequest();
      job.xhr = xhr;
      var data = new FormData();
      data.append('file', job.file);
      xhr.upload.addEventListener('progress', function (event) {
        Forum.keepActive(); // 上傳中不算閒置
        if (event.lengthComputable) { job.onProgress(Math.round(event.loaded / event.total * 100)); }
      });
      xhr.addEventListener('load', function () {
        if (xhr.status === 200) { job.onDone(JSON.parse(xhr.responseText)); } else { job.onError(errorMessage(xhr)); }
      });
      xhr.addEventListener('error', function () { job.onError('連線中斷，請重試。'); });
      xhr.addEventListener('loadend', function () { running--; next(); });
      xhr.open('POST', '/Uploads/Create');
      xhr.setRequestHeader('X-CSRF-TOKEN', Forum.csrfToken());
      xhr.setRequestHeader('X-Requested-With', 'XMLHttpRequest');
      xhr.send(data);
    }

    return {
      /** job: { file, onProgress, onDone, onError } */
      add: function (job) { waiting.push(job); next(); },
      cancel: function (job) {
        job.cancelled = true;
        if (job.xhr) { job.xhr.abort(); }
      }
    };
  }

  /** 移除已上傳但還沒送出的檔案。失敗也沒關係，伺服器 24 小時後會自動清除。 */
  function removeUploaded(id) {
    fetch('/Uploads/Remove/' + id, {
      method: 'POST',
      headers: { 'X-CSRF-TOKEN': Forum.csrfToken(), 'X-Requested-With': 'XMLHttpRequest' }
    }).catch(function () { });
  }

  /** 傳送前先檢查，讓使用者立即知道問題；伺服器仍會再檢查一次 */
  function validate(file, limits) {
    var dot = file.name.lastIndexOf('.');
    var extension = dot === -1 ? '' : file.name.substring(dot).toLowerCase();
    if (limits.extensions.indexOf(extension) === -1) { return '不接受' + (extension ? ' ' + extension + ' ' : '沒有副檔名') + '的檔案。'; }
    if (file.size === 0) { return '檔案是空的。'; }
    return file.size > limits.maxSizeMb * 1048576 ? '檔案超過 ' + limits.maxSizeMb + ' MB。' : null;
  }

  /**
   * 依個數與合計大小決定哪些檔案可以加入，超過的不上傳，才不會占用主機。
   * items 是已加入的檔案；invalid 的檔案必須移除才能送出，不計入合計。
   */
  function selectWithinLimits(files, items, limits) {
    var messages = [];
    var room = Math.max(0, limits.maxFiles - items.length);
    if (files.length > room) {
      messages.push('一次最多 ' + limits.maxFiles + ' 個檔案，超過的 ' + (files.length - room) + ' 個沒有加入。');
      files = files.slice(0, room);
    }
    var total = items.reduce(function (sum, item) { return item.invalid ? sum : sum + item.size; }, 0);
    var skipped = [];
    var accepted = files.filter(function (file) {
      if (validate(file, limits)) { return true; } // 加入清單並顯示原因，不會上傳
      if (total + file.size > limits.maxTotalMb * 1048576) { skipped.push(file.name); return false; }
      total += file.size;
      return true;
    });
    if (skipped.length > 0) {
      messages.push('附件合計不可超過 ' + limits.maxTotalMb + ' MB，以下檔案沒有加入，請分次送出：' + skipped.join('、'));
    }
    return { files: accepted, message: messages.join(' ') };
  }

  function readLimits(element) {
    return {
      maxSizeMb: Number(element.dataset.maxSizeMb),
      maxFiles: Number(element.dataset.maxFiles),
      maxTotalMb: Number(element.dataset.maxTotalMb),
      extensions: element.dataset.extensions.split(',')
    };
  }

  function bindDropZone(root, onFiles) {
    var zone = root.querySelector('[data-drop-zone]');
    var input = root.querySelector('[data-file-input]');
    input.addEventListener('change', function () {
      onFiles(Array.from(input.files));
      input.value = '';
    });
    ['dragenter', 'dragover'].forEach(function (name) {
      zone.addEventListener(name, function (event) { event.preventDefault(); zone.classList.add('is-over'); });
    });
    ['dragleave', 'drop'].forEach(function (name) {
      zone.addEventListener(name, function (event) { event.preventDefault(); zone.classList.remove('is-over'); });
    });
    zone.addEventListener('drop', function (event) { onFiles(Array.from(event.dataTransfer.files)); });
    // 沒有拖到框內時，避免瀏覽器直接打開檔案而離開頁面
    ['dragover', 'drop'].forEach(function (name) {
      window.addEventListener(name, function (event) { event.preventDefault(); });
    });
  }

  window.UploadQueue = { create: createQueue, removeUploaded: removeUploaded, validate: validate, selectWithinLimits: selectWithinLimits, readLimits: readLimits, bindDropZone: bindDropZone };
})();
