const { EditorState, Plugin } = require('prosemirror-state');
const { EditorView, Decoration, DecorationSet } = require('prosemirror-view');
const { schema } = require('prosemirror-schema-basic');
const { keymap } = require('prosemirror-keymap');
const { baseKeymap } = require('prosemirror-commands');

const messages = document.getElementById('messages');
const banner = document.getElementById('banner');
const sent = [];
let placeholderText = 'Work モードで作成';

// 本物と同じく、案内文は空の段落に付けた疑似要素で表示する。
const placeholder = new Plugin({
  props: {
    decorations(state) {
      if (state.doc.textContent !== '') return null;
      return DecorationSet.create(state.doc, [
        Decoration.node(0, state.doc.firstChild.nodeSize, { class: 'placeholder', 'data-placeholder': placeholderText }),
      ]);
    },
  },
});

function submit(state) {
  if (state.doc.textContent === '') return true;
  sent.push(state.doc.textBetween(0, state.doc.content.size, '\n'));
  addMessage(sent[sent.length - 1]);
  view.updateState(createState(''));
  return true;
}

function createState(text) {
  const paragraph = schema.node('paragraph', null, text ? [schema.text(text)] : []);
  return EditorState.create({
    doc: schema.node('doc', null, [paragraph]),
    plugins: [keymap({ Enter: submit }), keymap(baseKeymap), placeholder],
  });
}

const view = new EditorView(document.getElementById('editor'), {
  state: createState(''),
  attributes: { id: 'prompt-textarea', role: 'textbox', 'aria-multiline': 'true' },
});

function addMessage(text) {
  const article = document.createElement('article');
  const paragraph = document.createElement('p');
  paragraph.textContent = text;
  article.append(paragraph);
  messages.append(article);
  messages.scrollTop = messages.scrollHeight;
}

function openChat(topic) {
  messages.replaceChildren();
  for (let i = 1; i <= 40; i++) addMessage(`${topic}についての${i}番目の文章です。`);
  addMessage(`${topic}の説明の途中で`);
}

const fake = {
  state: () => ({ sent, draft: view.state.doc.textContent }),
  chat: (topic) => openChat(topic),
  // 実際のアプリと同じく、質問が1つだけで、どのチャットにも出る表示が並ぶ状態。
  shortChat: (question) => {
    messages.replaceChildren();
    for (const text of [question, 'コマンド実行済み', '最新の応答']) addMessage(text);
  },
  message: (text) => addMessage(text),
  draft: (text) => view.updateState(createState(text)),
  placeholder: (text) => { placeholderText = text; view.updateState(createState('')); },
  scrollTop: () => { messages.scrollTop = 0; },
  limit: (text) => {
    banner.hidden = !text;
    // 「|」の位置でリンクを挟み、文章が複数の部品に分かれる場合を再現する。
    // 改行の後ろは、日本語表示の実物と同じく見出しの下に別の段落で出す。
    const [heading, detail] = (text || '').split('\n');
    const [before, link, after] = heading.split('|');
    banner.replaceChildren(before);
    if (link) {
      const anchor = document.createElement('a');
      anchor.href = '#';
      anchor.textContent = link;
      banner.append(anchor, after);
    }
    if (detail) {
      const paragraph = document.createElement('p');
      paragraph.textContent = detail;
      banner.append(paragraph);
    }
  },
};

openChat('トランジスタ');
