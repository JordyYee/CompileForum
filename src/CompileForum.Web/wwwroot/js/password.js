/* 設定新密碼時即時檢查規則。只在瀏覽器執行，不會把輸入中的密碼傳出去；送出後主機會再檢查一次。 */
(function () {
  'use strict';

  var password = document.querySelector('[data-new-password]');
  var confirm = document.querySelector('[data-confirm-password]');
  var list = document.querySelector('[data-password-rules]');

  // 與 PasswordRules.IsStrong 相同
  var rules = {
    length: function (text) { return text.length >= Number(list.dataset.minLength); },
    letter: function (text) { return /\p{L}/u.test(text); },
    symbol: function (text) { return /[\p{P}\p{S}]/u.test(text); }
  };

  function update() {
    var valid = true;
    list.querySelectorAll('[data-rule]').forEach(function (item) {
      var met = rules[item.dataset.rule](password.value);
      valid = valid && met;
      item.classList.toggle('is-met', met);
      item.querySelector('i').className = met ? 'bi bi-check-circle-fill' : 'bi bi-circle';
    });
    password.setCustomValidity(valid || password.value === '' ? '' : '新密碼還沒有符合所有規則。');
    confirm.setCustomValidity(confirm.value === '' || confirm.value === password.value ? '' : '兩次輸入的密碼不同。');
  }

  password.addEventListener('input', update);
  confirm.addEventListener('input', update);
  update();
})();
