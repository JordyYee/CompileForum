/* 發新主題與回覆：多附件上傳、引用回覆 */
(function () {
  'use strict';

  function button(text, css, onClick) {
    var element = document.createElement('button');
    element.type = 'button';
    element.className = 'btn btn-sm ' + css;
    element.textContent = text;
    element.addEventListener('click', onClick);
    return element;
  }

  function initUploader(form) {
    var root = form.querySelector('[data-uploader]');
    var list = root.querySelector('[data-file-list]');
    var message = root.querySelector('[data-upload-error]');
    var limits = UploadQueue.readLimits(root);
    var queue = UploadQueue.create();
    var items = [];

    function showError(text) { message.textContent = text || ''; }

    function remove(item) {
      if (item.job) { queue.cancel(item.job); }
      if (item.hidden) { UploadQueue.removeUploaded(item.hidden.value); }
      items.splice(items.indexOf(item), 1);
      item.row.remove();
      showError();
    }

    function buildRow(item, name, size, row) {
      item.row = row || document.createElement('li');
      item.row.className = 'list-group-item d-flex flex-wrap align-items-center gap-2';
      var label = document.createElement('span');
      label.className = 'flex-grow-1 text-break';
      label.textContent = name + '（' + Forum.formatSize(size) + '）';
      item.progress = document.createElement('progress');
      item.progress.className = 'upload-progress';
      item.progress.max = 100;
      item.progress.setAttribute('aria-label', name + ' 的上傳進度');
      item.state = document.createElement('span');
      item.state.className = 'small';
      item.state.setAttribute('role', 'status');
      item.retry = button('重新上傳', 'btn-outline-primary', function () { upload(item); });
      item.retry.hidden = true;
      item.row.append(label, item.progress, item.state, item.retry, button('移除', 'btn-outline-danger', function () { remove(item); }));
      if (!row) { list.append(item.row); }
      items.push(item);
    }

    function setDone(item, id) {
      item.status = 'done';
      item.progress.hidden = true;
      item.state.className = 'small text-success';
      item.state.textContent = '已上傳';
      item.hidden = document.createElement('input');
      item.hidden.type = 'hidden';
      item.hidden.name = root.dataset.fieldName;
      item.hidden.value = id;
      item.row.append(item.hidden);
    }

    function setError(item, text, canRetry) {
      item.status = 'error';
      item.progress.hidden = true;
      item.state.className = 'small text-danger';
      item.state.textContent = text;
      item.retry.hidden = !canRetry;
    }

    function upload(item) {
      item.status = 'uploading';
      item.retry.hidden = true;
      item.progress.hidden = false;
      item.progress.value = 0;
      item.state.className = 'small text-secondary';
      item.state.textContent = '上傳中';
      item.job = {
        file: item.file,
        onProgress: function (percent) { item.progress.value = percent; },
        onDone: function (result) { setDone(item, result.id); },
        onError: function (text) { setError(item, text, true); }
      };
      queue.add(item.job);
    }

    function addFiles(files) {
      showError();
      var room = limits.maxFiles - items.length;
      if (files.length > room) {
        showError('一次最多 ' + limits.maxFiles + ' 個檔案，超過的 ' + (files.length - room) + ' 個沒有加入。');
        files = files.slice(0, room);
      }
      files.forEach(function (file) {
        var item = { file: file };
        buildRow(item, file.name, file.size);
        var problem = UploadQueue.validate(file, limits);
        if (problem) { setError(item, problem, false); } else { upload(item); }
      });
      if (files.length > 0) { Forum.markDirty(); }
    }

    list.querySelectorAll('[data-staged-id]').forEach(function (row) {
      var item = {};
      buildRow(item, row.dataset.fileName, Number(row.dataset.fileSize), row);
      setDone(item, row.dataset.stagedId);
    });

    form.addEventListener('submit', function (event) {
      var problem = items.some(function (i) { return i.status === 'uploading'; }) ? '檔案還在上傳，請等全部完成後再送出。'
        : items.some(function (i) { return i.status === 'error'; }) ? '有檔案上傳失敗，請重新上傳或移除後再送出。' : null;
      if (problem) {
        event.preventDefault();
        showError(problem);
      }
    });
    UploadQueue.bindDropZone(root, addFiles);
  }

  function initQuote() {
    var target = document.querySelector('[data-reply-content]');
    document.querySelectorAll('[data-quote]').forEach(function (element) {
      element.addEventListener('click', function () {
        var text = document.querySelector(element.dataset.quote).textContent.trim();
        var quoted = text.split('\n').map(function (line) { return '> ' + line; }).join('\n');
        target.value = (target.value ? target.value.trimEnd() + '\n\n' : '') +
          '引用 #' + element.dataset.quoteNumber + ' ' + element.dataset.quoteAuthor + '：\n' + quoted + '\n\n';
        target.focus();
        target.setSelectionRange(target.value.length, target.value.length);
        Forum.markDirty();
      });
    });
  }

  document.querySelectorAll('form[data-compose]').forEach(initUploader);
  initQuote();
})();
