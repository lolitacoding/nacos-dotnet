(function () {
  "use strict";

  function initThemeToggle() {
    var button = document.querySelector("[data-theme-toggle]");
    var root = document.documentElement;
    var themeColor = document.querySelector('meta[name="theme-color"]');

    function render() {
      var dark = root.dataset.theme === "dark";
      var label = dark ? "切换到亮色主题" : "切换到深色主题";
      button.setAttribute("aria-label", label);
      button.title = label;
      themeColor.content = dark ? "#0c1324" : "#ffffff";
    }

    button.addEventListener("click", function () {
      root.dataset.theme = root.dataset.theme === "dark" ? "light" : "dark";
      try {
        localStorage.setItem("nacos-site-theme", root.dataset.theme);
      } catch (_) {
        // The current page still works when storage is blocked.
      }
      render();
    });
    render();
  }

  function initTabs(root) {
    var tabs = Array.prototype.slice.call(root.querySelectorAll("[data-tab]"));
    var panels = Array.prototype.slice.call(root.querySelectorAll("[data-panel]"));
    if (!tabs.length || tabs.length !== panels.length) return;

    function select(index, focus) {
      tabs.forEach(function (tab, i) {
        var active = i === index;
        tab.setAttribute("aria-selected", active ? "true" : "false");
        tab.tabIndex = active ? 0 : -1;
        panels[i].hidden = !active;
      });
      if (focus) tabs[index].focus();
    }

    tabs.forEach(function (tab, index) {
      tab.addEventListener("click", function () {
        select(index, false);
      });
      tab.addEventListener("keydown", function (event) {
        var last = tabs.length - 1;
        var next = null;
        switch (event.key) {
          case "ArrowRight":
          case "ArrowDown":
            next = index === last ? 0 : index + 1;
            break;
          case "ArrowLeft":
          case "ArrowUp":
            next = index === 0 ? last : index - 1;
            break;
          case "Home":
            next = 0;
            break;
          case "End":
            next = last;
            break;
          default:
            return;
        }
        event.preventDefault();
        select(next, true);
      });
    });

    var initial = tabs.findIndex(function (tab) {
      return tab.getAttribute("aria-selected") === "true";
    });
    select(initial < 0 ? 0 : initial, false);
  }

  function copyText(text) {
    if (navigator.clipboard && window.isSecureContext) {
      return navigator.clipboard.writeText(text);
    }
    return new Promise(function (resolve, reject) {
      var area = document.createElement("textarea");
      area.value = text;
      area.setAttribute("readonly", "");
      area.style.position = "fixed";
      area.style.opacity = "0";
      document.body.appendChild(area);
      area.select();
      try {
        if (document.execCommand("copy")) {
          resolve();
        } else {
          reject(new Error("copy failed"));
        }
      } catch (error) {
        reject(error);
      } finally {
        document.body.removeChild(area);
      }
    });
  }

  function initCopyButton(block) {
    var button = document.createElement("button");
    var label = block.classList.contains("install") ? "复制安装命令" : "复制代码";
    var status = document.createElement("span");
    var timer;
    button.type = "button";
    button.className = "copy";
    button.title = label;
    button.setAttribute("aria-label", label);
    button.innerHTML = '<svg viewBox="0 0 24 24" aria-hidden="true"><rect x="8" y="8" width="13" height="13" rx="2"/><path d="M15 5V4a1 1 0 0 0-1-1H5a2 2 0 0 0-2 2v9a1 1 0 0 0 1 1h1"/></svg>';
    status.setAttribute("role", "status");
    block.append(button, status);

    function report(message) {
      clearTimeout(timer);
      status.textContent = message;
      timer = setTimeout(function () { status.textContent = ""; }, 1800);
    }

    button.addEventListener("click", function () {
      copyText(block.querySelector("code").textContent).then(
        function () { report("已复制"); },
        function () { report("请手动复制"); }
      );
    });
  }

  initThemeToggle();
  document.querySelectorAll("[data-tabs]").forEach(initTabs);
  document.querySelectorAll(".install, .editor, .panel").forEach(initCopyButton);
})();
