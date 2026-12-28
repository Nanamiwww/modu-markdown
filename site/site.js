"use strict";

const byId = id => document.getElementById(id);

// Keep the GIF out of the initial load. Without dialog support both media links
// still open the original file, including the currently selected theme.
const shot = byId("screenshot");
const themes = document.querySelectorAll("[data-theme]");
function selectTheme(name) {
  const img = byId("screen");
  const theme = name === "dark" ? "深色" : "浅色";
  img.src = "assets/" + name + ".png";
  img.alt = "放大" + theme + "界面截图，查看科研阅读工作台的公式、表格与流程图";
  shot.href = img.src;
  themes.forEach(button => button.setAttribute("aria-pressed", String(button.dataset.theme === name)));
}

document.querySelector(".switch").hidden = false;
themes.forEach(button => button.addEventListener("click", () => selectTheme(button.dataset.theme)));
if (matchMedia("(prefers-color-scheme: dark)").matches) selectTheme("dark");

const viewer = byId("viewer");
if (viewer.showModal) {
  const media = viewer.querySelector(".media");
  const zoom = byId("zoom");
  const expand = byId("expand-screen");
  function openViewer(link) {
    const isDemo = link === byId("demo");
    const image = new Image();
    byId("media-title").textContent = isDemo ? "墨读操作演示" : "科研阅读工作台";
    image.alt = isDemo ? "墨读 Markdown 操作演示" : byId("screen").alt.slice(2);
    image.addEventListener("error", () => {
      if (media.contains(image)) media.textContent = "图片未能加载，请关闭后重试。";
    });
    image.src = link.href;
    media.replaceChildren(image);
    media.classList.remove("original");
    zoom.setAttribute("aria-pressed", "false");
    zoom.textContent = "原始大小";
    viewer.showModal();
  }
  for (const link of [shot, byId("demo")]) {
    link.setAttribute("aria-haspopup", "dialog");
    link.addEventListener("click", event => {
      if (event.ctrlKey || event.shiftKey || event.metaKey || event.altKey) return;
      event.preventDefault();
      openViewer(link);
    });
  }
  expand.hidden = false;
  expand.addEventListener("click", () => openViewer(shot));
  zoom.addEventListener("click", () => {
    const original = media.classList.toggle("original");
    zoom.setAttribute("aria-pressed", String(original));
    zoom.textContent = original ? "适应窗口" : "原始大小";
  });
  byId("close-viewer").addEventListener("click", () => viewer.close());
  viewer.addEventListener("click", event => {
    if (event.target === viewer) viewer.close();
  });
  viewer.addEventListener("close", () => {
    if (!viewer.open) media.replaceChildren();
  });
}

function normalize(text) {
  return text.normalize("NFKC").toLowerCase().replace(/\s*\+\s*/g, "+").replace(/−/g, "-");
}

function setupReference(groups) {
  const query = byId("query");
  const categories = byId("categories");
  const topic = byId("topic");
  const more = byId("more");
  const reset = byId("reset");
  const entries = byId("entries");
  const pageSize = groups.length;
  const records = [];
  const names = ["全部主题"];
  for (const group of groups) {
    names.push(group.name);
    group.entries.forEach((item, rank) => {
      const guide = item.guide || group.guide;
      const search = normalize([group.name, group.keywords, group.formula ? "LaTeX 离线公式" : "",
        item.title, item.text, item.keywords, item.source].join(" "));
      records.push({ ...item, group: group.name, rank, guide, search });
    });
  }
  // Introduce one example from each topic before showing more of the same kind.
  records.sort((a, b) => a.rank - b.rank);

  let active = 0;
  let matches = [];
  names.forEach((name, index) => {
    const button = document.createElement("button");
    button.type = "button";
    button.append(name, document.createElement("span"));
    button.addEventListener("click", () => {
      active = index;
      filterEntries();
    });
    categories.append(button);
    topic.add(new Option(name, String(index)));
  });

  async function copy(button, code, name) {
    const label = button.querySelector("span");
    const icon = button.querySelector("use");
    const status = byId("notice");
    try {
      await navigator.clipboard.writeText(code.textContent);
      label.textContent = "已复制";
      icon.setAttribute("href", "#check");
      status.textContent = "已复制" + name;
    } catch {
      // file:// and denied clipboard permissions must still allow manual copying.
      const range = document.createRange();
      range.selectNodeContents(code);
      const selection = window.getSelection();
      selection.removeAllRanges();
      selection.addRange(range);
      label.textContent = "已选中，请手动复制";
      status.textContent = "写法已选中，请手动复制。";
    }
    setTimeout(() => {
      label.textContent = "复制";
      icon.setAttribute("href", "#copy");
    }, 2500);
  }

  function showNextBatch() {
    const start = entries.childElementCount;
    for (const item of matches.slice(start, start + pageSize)) {
      const row = byId("entry").content.firstElementChild.cloneNode(true);
      row.querySelector("h3").textContent = item.title;
      row.querySelector("p").textContent = item.text;
      const guide = row.querySelector("a");
      const path = item.guide === "使用说明" ? "使用说明.md" : "docs/" + item.guide + ".md";
      guide.href = "https://github.com/Nanamiwww/modu-markdown/blob/v3.2.0/" + path;
      guide.setAttribute("aria-label", "查看" + item.title + "的指南");
      if (item.source) {
        const code = row.querySelector("code");
        const button = row.querySelector("button");
        code.textContent = item.source;
        button.setAttribute("aria-label", "复制" + item.title + "示例");
        button.addEventListener("click", () => copy(button, code, item.title));
      } else {
        row.querySelector(".snippet").remove();
      }
      entries.append(row);
    }
    const shown = entries.childElementCount;
    more.hidden = shown === matches.length;
    more.textContent = "显示更多（剩余 " + (matches.length - shown) + " 条）";
    byId("count").textContent = names[active] + " · " + shown + " / " + matches.length + " 条";
    if (start > 0) {
      const next = entries.children[start];
      next.tabIndex = -1;
      next.focus({preventScroll: true});
      next.scrollIntoView({block: "nearest"});
    }
  }

  function filterEntries() {
    const words = normalize(query.value.trim()).split(/\s+/);
    const hits = records.filter(record => words.every(word => record.search.includes(word)));
    names.forEach((name, index) => {
      const count = index ? hits.filter(item => item.group === name).length : hits.length;
      const button = categories.children[index];
      button.setAttribute("aria-pressed", String(active === index));
      button.querySelector("span").textContent = count;
      topic.options[index].textContent = name + " (" + count + ")";
    });
    topic.selectedIndex = active;
    matches = active ? hits.filter(item => item.group === names[active]) : hits;
    entries.replaceChildren();
    byId("empty").hidden = matches.length > 0;
    reset.hidden = !active && !query.value;
    showNextBatch();
  }

  topic.addEventListener("change", () => {
    active = topic.selectedIndex;
    filterEntries();
  });
  more.addEventListener("click", showNextBatch);
  query.addEventListener("input", filterEntries);
  reset.addEventListener("click", () => {
    query.value = "";
    active = 0;
    filterEntries();
    query.focus();
  });
  document.addEventListener("keydown", event => {
    if (viewer.open || event.defaultPrevented || event.isComposing || event.ctrlKey || event.metaKey || event.altKey) return;
    if (event.target === query) {
      if (event.key === "Escape") {
        event.preventDefault();
        query.value = "";
        filterEntries();
      }
    } else if (event.key === "/" && !event.target.matches("input, textarea, select, [contenteditable]")) {
      event.preventDefault();
      query.focus();
      query.select();
      query.scrollIntoView({block: "center"});
    }
  });

  // Export the same sources displayed on screen. Include live formula examples
  // so the desktop app itself can show the matching typesetting offline.
  byId("save").addEventListener("click", () => {
    const blocks = ["# 墨读 Markdown 3.2.0 速查表", "按 Ctrl+2 分栏阅读，Ctrl+F 查找。以下使用默认快捷键。"];
    for (const group of groups) {
      blocks.push("## " + group.name);
      for (const item of group.entries) {
        blocks.push("### " + item.title, item.text);
        if (!item.source) continue;
        blocks.push("````markdown\n" + item.source + "\n````");
        if (group.formula) blocks.push(item.source);
      }
    }
    const url = URL.createObjectURL(new Blob([blocks.join("\n\n") + "\n"], {type: "text/markdown;charset=utf-8"}));
    const download = document.createElement("a");
    download.href = url;
    download.download = "墨读 Markdown 速查表.md";
    document.body.append(download);
    download.click();
    download.remove();
    setTimeout(() => URL.revokeObjectURL(url), 30000);
  });

  filterEntries();
  byId("lookup").hidden = false;
  byId("quick-links").hidden = true;
}

if (typeof referenceGroups !== "undefined") setupReference(referenceGroups);
