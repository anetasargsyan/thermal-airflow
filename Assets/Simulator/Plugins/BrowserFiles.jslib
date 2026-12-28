mergeInto(LibraryManager.library, {
  // The page around the app shows the guide.
  ThermalAirflowShowGuide: function () { window.showGuide(); },

  // Offers text as a download. Nothing leaves the computer.
  ThermalAirflowSaveFile: function (namePointer, textPointer) {
    var link = document.createElement('a');
    link.href = URL.createObjectURL(new Blob([UTF8ToString(textPointer)], { type: 'application/json' }));
    link.download = UTF8ToString(namePointer);
    link.click();
    setTimeout(function () { URL.revokeObjectURL(link.href); }, 10000);
  },

  // Lets the user pick a file and passes its text to the callback.
  ThermalAirflowOpenFile: function (mostBytes, callback) {
    var input = document.createElement('input');
    input.type = 'file';
    input.accept = '.json,application/json';
    input.onchange = function () {
      var file = input.files[0];
      if (!file) return;
      var send = function (text) {
        var pointer = stringToNewUTF8(text);
        {{{ makeDynCall('vi', 'callback') }}}(pointer);
        _free(pointer);
      };
      if (file.size > mostBytes) { send('too large'); return; }
      file.text().then(send, function () { send(''); });
    };
    input.click();
  }
});
