mergeInto(LibraryManager.library, {
  DriftPublishTelemetryJson: function (jsonPtr) {
    try {
      var raw = UTF8ToString(jsonPtr);
      window.__driftTelemetry = JSON.parse(raw);
    } catch (e) {}
  },

  DriftCopyToClipboard: function (strPtr) {
    try {
      var text = UTF8ToString(strPtr);
      if (navigator.clipboard && navigator.clipboard.writeText) {
        navigator.clipboard.writeText(text).catch(function () {});
        return;
      }
      var ta = document.createElement("textarea");
      ta.value = text;
      ta.style.position = "fixed";
      ta.style.opacity = "0";
      document.body.appendChild(ta);
      ta.focus();
      ta.select();
      try { document.execCommand("copy"); } catch (err) {}
      document.body.removeChild(ta);
    } catch (e) {}
  }
});
