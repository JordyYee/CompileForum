/* 批次上傳：上傳檔案、顯示建議的主題、讓使用者調整、一次送出 */
(function () {
  'use strict';

  var root = document.getElementById('batch');
  var limits = UploadQueue.readLimits(root);
  var queue = UploadQueue.create();
  var groupSelect = document.getElementById('batchGroup');
  var rowTemplate = document.getElementById('batchRowTemplate');
  var rowsElement = root.querySelector('[data-batch-rows]');
  var submitButton = root.querySelector('[data-batch-submit]');
  var errorElement = root.querySelector('[data-batch-error]');
  var items = [];
  var matchRound = 0;
  var submitting = false;

  var STATUS = {
    matched: { text: '已找到', css: 'text-bg-success' },
    create: { text: '將新增', css: 'text-bg-info' },
    chosen: { text: '已選擇', css: 'text-bg-success' },
    pending: { text: '需處理', css: 'text-bg-warning' },
    matching: { text: '比對中', css: 'text-bg-light border' }
  };

  function showError(text) { errorElement.textContent = text || ''; }

  async function request(url, body) {
    var headers = { 'X-Requested-With': 'XMLHttpRequest' };
    if (body) {
      headers['Content-Type'] = 'application/json';
      headers['X-CSRF-TOKEN'] = Forum.csrfToken();
    }
    var response;
    try {
      response = await fetch(url, body ? { method: 'POST', headers: headers, body: JSON.stringify(body) } : { headers: headers });
    } catch {
      throw new Error('連線中斷，請重試。');
    }
    if (response.ok) { return response.json(); }
    if (response.status === 401 || response.status === 403) { throw new Error('登入已逾時，請在新分頁重新登入後再試。'); }
    var data = await response.json().catch(function () { return {}; });
    throw new Error(data.error || '伺服器無法處理，請稍後再試。');
  }

  /* ---------- 每一列 ---------- */

  function needsTarget(item) { return !item.topicId && !item.subject; }

  function render(item) {
    var cell = function (name) { return item.row.querySelector('[data-cell="' + name + '"]'); };
    var status = STATUS[item.matching ? 'matching' : needsTarget(item) ? 'pending' : item.subject ? 'create' : item.manual ? 'chosen' : 'matched'];
    cell('status').className = 'badge ' + status.css;
    cell('status').textContent = status.text;
    cell('newBadge').hidden = !item.subject;
    cell('target').textContent = item.matching ? '' : item.topicSubject || item.subject ||
      (item.candidates.length > 0 ? '找到 ' + item.candidates.length + ' 個可能的主題，請選擇' : '請選擇主題');
    item.row.querySelector('[data-action="edit"]').textContent = needsTarget(item) ? '選擇' : '更改';
    item.row.querySelector('[data-action="edit"]').disabled = item.matching || !groupSelect.value;
    item.row.classList.toggle('table-warning', !item.matching && needsTarget(item));
    item.row.querySelector('progress').hidden = item.upload !== 'uploading';
    cell('error').textContent = item.uploadError || '';
    item.row.querySelector('[data-action="retry"]').hidden = !(item.upload === 'error' && item.canRetry);
    renderSummary();
  }

  function renderSummary() {
    root.querySelectorAll('[data-batch-result]').forEach(function (element) { element.hidden = items.length === 0; });
    var targets = new Set(items.filter(function (i) { return !needsTarget(i); })
      .map(function (i) { return i.topicId ? 'id:' + i.topicId : 'new:' + i.subject.toLowerCase(); }));
    var pending = items.filter(needsTarget).length;
    var uploading = items.filter(function (i) { return i.upload === 'uploading'; }).length;
    var failed = items.filter(function (i) { return i.upload === 'error'; }).length;
    var problems = [];
    if (pending > 0) { problems.push(pending + ' 個檔案還沒有主題'); }
    if (uploading > 0) { problems.push(uploading + ' 個檔案上傳中'); }
    if (failed > 0) { problems.push(failed + ' 個檔案上傳失敗'); }

    root.querySelector('[data-batch-summary]').textContent = '共 ' + items.length + ' 個檔案，' + targets.size + ' 個主題';
    root.querySelector('[data-batch-hint]').textContent = problems.length > 0 ? '還不能送出：' + problems.join('、') + '。' : '同一個主題的檔案會合併成一則帖子。';
    submitButton.textContent = submitting ? '送出中…' : '送出 ' + targets.size + ' 個主題';
    submitButton.disabled = submitting || items.length === 0 || problems.length > 0;
  }

  function upload(item) {
    item.upload = 'uploading';
    item.uploadError = '';
    var progress = item.row.querySelector('progress');
    progress.value = 0;
    item.job = {
      file: item.file,
      onProgress: function (percent) { progress.value = percent; },
      onDone: function (result) { item.upload = 'done'; item.attachmentId = result.id; render(item); },
      onError: function (text) { item.upload = 'error'; item.canRetry = true; item.uploadError = text; render(item); }
    };
    queue.add(item.job);
    render(item);
  }

  function remove(item) {
    queue.cancel(item.job || {});
    if (item.attachmentId) { UploadQueue.removeUploaded(item.attachmentId); }
    items.splice(items.indexOf(item), 1);
    item.row.remove();
    showError();
    renderSummary();
    if (items.length === 0) { Forum.markClean(); }
  }

  function addFiles(files) {
    showError();
    if (!groupSelect.value) {
      showError('請先選擇組別，再加入檔案。');
      groupSelect.focus();
      return;
    }
    var room = limits.maxFiles - items.length;
    if (files.length > room) {
      showError('一次最多 ' + limits.maxFiles + ' 個檔案，超過的 ' + (files.length - room) + ' 個沒有加入。');
      files = files.slice(0, room);
    }
    var added = files.map(function (file) {
      var row = rowTemplate.content.firstElementChild.cloneNode(true);
      var item = { file: file, row: row, candidates: [], matching: true };
      row.querySelector('[data-cell="name"]').textContent = file.name;
      row.querySelector('[data-cell="size"]').textContent = Forum.formatSize(file.size);
      row.querySelector('[data-action="edit"]').addEventListener('click', function () { openTarget(item); });
      row.querySelector('[data-action="edit"]').setAttribute('aria-label', '選擇 ' + file.name + ' 的主題');
      row.querySelector('[data-action="remove"]').addEventListener('click', function () { remove(item); });
      row.querySelector('[data-action="remove"]').setAttribute('aria-label', '移除 ' + file.name);
      row.querySelector('[data-action="retry"]').addEventListener('click', function () { upload(item); });
      rowsElement.append(row);
      items.push(item);
      var problem = UploadQueue.validate(file, limits);
      if (problem) {
        item.upload = 'error';
        item.canRetry = false;
        item.uploadError = problem + '請移除這個檔案。';
        render(item);
      } else {
        upload(item);
      }
      return item;
    });
    if (added.length > 0) {
      Forum.markDirty();
      match(added);
    }
  }

  /* ---------- 比對主題 ---------- */

  function setTarget(item, target) {
    item.topicId = target.topicId || null;
    item.topicSubject = target.topicSubject || null;
    item.subject = target.subject || null;
    item.manual = Boolean(target.manual);
  }

  async function match(targets) {
    var round = matchRound;
    var groupId = Number(groupSelect.value);
    targets.forEach(function (item) { item.matching = true; render(item); });
    try {
      var results = await request(root.dataset.matchUrl, { groupId: groupId, fileNames: targets.map(function (i) { return i.file.name; }) });
      if (round !== matchRound) { return; } // 比對期間換了組別
      targets.forEach(function (item, index) {
        var result = results[index];
        item.candidates = result.topics;
        item.suggestedSubject = result.suggestedSubject;
        setTarget(item, result.status === 'matched' ? { topicId: result.topics[0].id, topicSubject: result.topics[0].subject }
          : result.status === 'new' ? { subject: result.suggestedSubject } : {});
      });
    } catch (error) {
      if (round !== matchRound) { return; }
      showError('無法比對主題：' + error.message + '可以按「選擇」自行指定。');
    }
    targets.forEach(function (item) { item.matching = false; render(item); });
  }

  groupSelect.addEventListener('change', function () {
    showError();
    matchRound++;
    items.forEach(function (item) { item.candidates = []; setTarget(item, {}); });
    if (groupSelect.value && items.length > 0) { match(items.slice()); } else { items.forEach(function (item) { item.matching = false; render(item); }); }
  });

  /* ---------- 選擇主題的視窗 ---------- */

  var modalElement = document.getElementById('targetModal');
  var modal = new bootstrap.Modal(modalElement);
  var targetList = modalElement.querySelector('[data-target-list]');
  var queryInput = document.getElementById('targetQuery');
  var subjectInput = document.getElementById('targetSubject');
  var editing = null;

  function choose(target) {
    target.manual = true;
    setTarget(editing, target);
    render(editing);
    modal.hide();
  }

  function showTopics(topics, emptyText) {
    targetList.replaceChildren();
    if (topics.length === 0) {
      var empty = document.createElement('p');
      empty.className = 'text-secondary mb-0';
      empty.textContent = emptyText;
      targetList.append(empty);
    }
    topics.forEach(function (topic) {
      var option = document.createElement('button');
      option.type = 'button';
      option.className = 'list-group-item list-group-item-action text-break';
      option.textContent = topic.subject;
      if (editing.topicId === topic.id) { option.classList.add('active'); option.setAttribute('aria-current', 'true'); }
      option.addEventListener('click', function () { choose({ topicId: topic.id, topicSubject: topic.subject }); });
      targetList.append(option);
    });
  }

  function openTarget(item) {
    editing = item;
    modalElement.querySelector('[data-target-file]').textContent = item.file.name;
    queryInput.value = '';
    subjectInput.value = item.subject || item.suggestedSubject || '';
    showTopics(item.candidates, '沒有建議的主題，請輸入關鍵字搜尋。');
    modal.show();
  }

  modalElement.addEventListener('shown.bs.modal', function () { queryInput.focus(); });
  modalElement.querySelector('[data-target-search]').addEventListener('submit', async function (event) {
    event.preventDefault();
    var url = root.dataset.topicsUrl + '?' + new URLSearchParams({ groupId: groupSelect.value, q: queryInput.value });
    try {
      showTopics(await request(url), '找不到符合的主題，請換一個關鍵字，或在下面開一個新主題。');
    } catch (error) {
      showTopics([], error.message);
    }
  });
  modalElement.querySelector('[data-target-new]').addEventListener('submit', function (event) {
    event.preventDefault();
    var subject = subjectInput.value.trim();
    if (subject) { choose({ subject: subject }); }
  });

  /* ---------- 送出 ---------- */

  submitButton.addEventListener('click', async function () {
    submitting = true;
    showError();
    renderSummary();
    try {
      var result = await request(root.dataset.submitUrl, {
        groupId: Number(groupSelect.value),
        content: document.getElementById('batchContent').value,
        items: items.map(function (i) { return { attachmentId: i.attachmentId, topicId: i.topicId, subject: i.subject }; })
      });
      Forum.markClean();
      window.location.assign(result.redirect);
    } catch (error) {
      submitting = false;
      renderSummary();
      showError('沒有送出：' + error.message);
      errorElement.scrollIntoView({ block: 'center' });
    }
  });

  UploadQueue.bindDropZone(root, addFiles);
})();
