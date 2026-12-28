'use strict';

// The texts of the data come from commits, files and authors, and anybody can choose them. They reach the page only as text, through
// 'textContent' and 'append', and never as HTML.
(() => {
  const PLAY_INTERVAL = 1500;
  const LONG_LIST = 20;
  const SHORT_ID_LENGTH = 7;
  const NO_TYPE = '(none)';
  const REPOSITORY = '.';

  const MARKS = {
    changed: ['changed', 'a file of the item changed'],
    input: ['input changed', 'a file changed that the item uses, such as one for the whole repository'],
    uses: ['uses it', 'the item uses another item that is affected'],
    everything: ['counts as changed', 'there is no commit to compare with'],
    asked: ['asked for', 'a commit names the item in a trailer or releases it'],
    started: ['▶ event', 'the event started there'],
  };

  const byId = id => document.getElementById(id);
  const data = JSON.parse(byId('data').textContent);

  // The newest step comes first, in the data and on the page.
  const steps = data.steps;
  const NOTHING_TO_SHOW = steps.length > 0 ? `No ${data.unit} fits the filters.` : 'There is no commit to show.';
  const commitList = byId('commits');
  const details = byId('step');
  const map = byId('map');
  const tree = byId('tree');
  const toolbar = byId('toolbar');
  const filters = { item: byId('filter-item'), event: byId('filter-event'), type: byId('filter-type'), started: byId('filter-started') };
  const rows = new Map(steps.map(step => [step, createRow(step)]));

  let visible = [];
  let current = null;
  let timer = null;
  let treeNodes = new Map();
  let treeList = null;

  function create(name, className, ...children) {
    const node = document.createElement(name);

    if (className) {
      node.className = className;
    }

    node.append(...children.filter(child => child !== null));
    return node;
  }

  function count(number, name) {
    return `${number} ${name}${number === 1 ? '' : 's'}`;
  }

  function getEvents(step) {
    return step.stages.flatMap(stage => stage.events);
  }

  function isAtOrBelow(path, folder) {
    return folder === REPOSITORY || path === folder || path.startsWith(`${folder}/`);
  }

  function createId(id) {
    return create('span', 'id', id.slice(0, SHORT_ID_LENGTH));
  }

  function createTime(date) {
    // As the clock of the person showed it, like in git.
    const time = create('time', '', date.slice(0, 16).replace('T', ' '));
    time.dateTime = date;
    return time;
  }

  function createMark(mark, text) {
    return create('span', `mark ${mark}`, text);
  }

  function createRow(step) {
    const events = getEvents(step);
    const [state, text] = step.errors.length > 0 ? ['failed', 'cannot be planned']
      : events.length > 0 ? ['started', `▶ starts ${count(events.length, 'event')}`]
      : ['', ''];

    const button = create('button', '',
      create('span', 'subject', step.title),
      create('span', 'muted', createId(step.id), ' ', createTime(step.committed), ' ', step.author),
      ...step.types.flatMap(type => [createMark('type', type), ' ']),
      text ? createMark(state, text) : null);

    button.type = 'button';
    button.tabIndex = -1;
    button.addEventListener('click', () => {
      stop();
      select(step, { isQuiet: true });
    });

    return create('li', state, button);
  }

  function hasType(step) {
    const type = filters.type.value;
    return !type || (type === NO_TYPE ? step.types.length < 1 : step.types.includes(type));
  }

  // The same rules as the options --item and --event.
  function matches(step) {
    const item = filters.item.value;
    const event = filters.event.value;
    const events = getEvents(step);
    const contains = paths => !item || paths.some(path => isAtOrBelow(path, item));

    if (!hasType(step) || (filters.started.checked && events.length < 1)) {
      return false;
    }

    return event
      ? events.some(started => started.event === event && contains(data.lists[started.covered]))
      : contains(step.items.map(affected => affected.path)) || events.some(started => contains(started.affected));
  }

  function applyFilters() {
    visible = steps.filter(matches);
    commitList.replaceChildren(...visible.map(step => rows.get(step)));

    // Nobody knows whether they fit. Only the type of a commit is known without a plan.
    const all = count(steps.length, data.unit);
    const unplanned = steps.filter(step => step.errors.length > 0 && hasType(step) && !visible.includes(step)).length;

    byId('count').textContent = (visible.length === steps.length ? all : `${visible.length} of ${all}`)
      + (unplanned > 0 ? `, without ${unplanned} that cannot be planned` : '');

    select(findNearest());
  }

  function findNearest() {
    if (visible.length < 1 || current === null) {
      return visible[0] ?? null;
    }

    const place = steps.indexOf(current);
    const distances = visible.map(step => Math.abs(steps.indexOf(step) - place));
    return visible[distances.indexOf(Math.min(...distances))];
  }

  function select(step, { isQuiet = false, withFocus = false, keepsPage = false } = {}) {
    if (current !== null) {
      const button = rows.get(current).firstChild;
      button.tabIndex = -1;
      button.removeAttribute('aria-current');
    }

    current = step ?? current;
    const index = visible.indexOf(step);
    setAvailable('previous', index >= 0 && index < visible.length - 1);
    setAvailable('next', index > 0);
    setAvailable('play', visible.length > 1);
    const scrollToStep = findScroll();
    const isInDetails = showStep(step);
    showMap(step);
    scrollToStep();

    if (step !== null) {
      const button = rows.get(step).firstChild;
      button.tabIndex = 0;
      button.setAttribute('aria-current', 'true');
      showRow(button);

      if (withFocus) {
        button.focus({ preventScroll: keepsPage });
      }
    }

    // A screen reader reads what gets the focus anyway, and nobody can listen to a new commit every second.
    byId('status').textContent = isQuiet || withFocus || isInDetails ? '' : describe(step, index);
  }

  // In a narrow window the list is above the details, and nobody who reads them wants to be taken back to it.
  function showRow(button) {
    const list = commitList.parentElement;

    if (getComputedStyle(list).position === 'sticky') {
      button.scrollIntoView({ block: 'nearest' });
      return;
    }

    const row = button.getBoundingClientRect();
    const box = list.getBoundingClientRect();
    list.scrollTop += Math.min(0, row.top - box.top) + Math.max(0, row.bottom - box.bottom);
  }

  // A new step starts with its title. Who looks at the map below the details keeps it in its place, whatever the details need.
  function findScroll() {
    const getHidden = () => details.getBoundingClientRect().top - Math.max(0, toolbar.getBoundingClientRect().bottom);
    const top = map.getBoundingClientRect().top;
    const isAtMap = getHidden() < 0 && top >= details.getBoundingClientRect().bottom - 1 && top < innerHeight / 2;

    return () => scrollBy(0, isAtMap ? map.getBoundingClientRect().top - top : Math.min(0, getHidden()));
  }

  function setAvailable(button, isAvailable) {
    // Not 'disabled', which would take the focus away from the button.
    byId(button).setAttribute('aria-disabled', String(!isAvailable));
  }

  function describe(step, index) {
    if (step === null) {
      return NOTHING_TO_SHOW;
    }

    const events = getEvents(step);
    const result = step.errors.length > 0 ? 'It cannot be planned.'
      : events.length > 0 ? `It starts ${events.map(event => `${event.event} ${event.item}`).join(', ')}.`
      : 'No event starts.';

    return `${data.unit === 'step' ? 'Step' : 'Commit'} ${visible.length - index} of ${visible.length}: ${step.title}. ${result}`;
  }

  // Forward is forward in time, which is up in the list.
  function go(offset, options) {
    const index = visible.indexOf(current) - offset;

    if (!visible.includes(current) || index < 0 || index >= visible.length) {
      return false;
    }

    select(visible[index], options);
    return true;
  }

  function play() {
    if (visible.length < 2) {
      return;
    }

    if (visible.indexOf(current) === 0) {
      select(visible[visible.length - 1], { isQuiet: true });
    }

    byId('play-icon').textContent = '❚❚';
    byId('play-text').textContent = 'Pause';
    timer = setInterval(() => {
      if (!go(1, { isQuiet: true }) || visible.indexOf(current) === 0) {
        stop();
      }
    }, PLAY_INTERVAL);
  }

  function stop() {
    clearInterval(timer);
    timer = null;
    byId('play-icon').textContent = '▶';
    byId('play-text').textContent = 'Play';
  }

  function createList(entries, createEntry, className = '') {
    const list = create('ul', className);

    // One after another: a call cannot have as many arguments as a commit can have files.
    for (const entry of entries) {
      list.append(create('li', '', ...[createEntry(entry)].flat()));
    }

    return list;
  }

  function createSection(title, entries, createEntry) {
    if (entries.length < 1) {
      return [];
    }

    const heading = create('h3', '', `${title} (${entries.length})`);

    if (entries.length <= LONG_LIST) {
      return [heading, createList(entries, createEntry)];
    }

    // A commit can change thousands of files, so a long list is created when somebody opens it.
    const section = create('details', '', create('summary', '', `Show all ${entries.length}`));
    section.addEventListener('toggle', () => section.append(createList(entries, createEntry)), { once: true });
    return [heading, section];
  }

  function createEvent(event) {
    const place = event.environment ? ` in the environment '${event.environment}'` : '';

    return create('div', 'event',
      create('strong', '', `${event.event} ${event.item}`),
      create('div', 'muted', `script '${event.script}' on ${event.runner}${place}`),
      create('div', '', event.reason));
  }

  function createSkipped(skipped) {
    return [create('strong', '', `${skipped.event} ${skipped.item}`), `: ${skipped.reason}`];
  }

  function createItem(item) {
    const reasons = item.reasons.map(reason => reason.map(text => data.texts[text]).join('; '));

    if (item.more > 0) {
      reasons.push(`and ${count(item.more, 'more reason')}`);
    }

    return [create('code', '', item.path), ' ', createMark(item.mark, MARKS[item.mark][0]), createList(reasons, reason => reason)];
  }

  function createCommit(commit) {
    return [createId(commit.id), ` ${commit.subject} `, create('span', 'muted', commit.author)];
  }

  function showStep(step) {
    const hadFocus = details.contains(document.activeElement);
    const title = create('h2', '', step?.title ?? NOTHING_TO_SHOW);
    title.id = 'step-title';
    title.tabIndex = -1;
    details.replaceChildren(title, ...(step === null ? [] : createDetails(step)));

    if (hadFocus) {
      title.focus({ preventScroll: true });
    }

    return hadFocus;
  }

  function createDetails(step) {
    const ignored = new Set(step.ignored);

    return [
      create('p', 'muted', create('span', 'id', step.id)),
      create('p', 'muted', `${step.author}, committed `, createTime(step.committed), ...(step.written ? [', written ', createTime(step.written)] : [])),
      create('p', '', step.summary),
      ...(step.errors.length > 0
        ? [create('div', 'errors', create('strong', '', 'It cannot be planned:'), createList(step.errors, error => error))]
        : createPlan(step)),
      ...createSection('Notes', step.notes, note => note),
      ...createSection('Commits', step.commits, createCommit),
      ...createSection('Changed files', step.files, file => [
        create('code', '', file),
        ...(ignored.has(file) ? [' ', createMark('type', 'ignored by mrepo.json')] : []),
      ]),
    ];
  }

  function createPlan(step) {
    return [
      ...(step.unknown ? [create('p', 'message', step.unknown)] : []),
      create('h3', '', 'Started'),
      ...(step.stages.length > 0 ? [] : [create('p', '', 'No event starts.')]),
      ...step.stages.flatMap(stage => [create('h4', '', `Stage ${stage.name}`), createList(stage.events, createEvent, 'plain')]),
      ...createSection('Problems', step.problems, problem => problem),
      ...createSection('Not started, although something is affected', step.skipped.filter(skipped => skipped.isAffected), createSkipped),
      ...createSection('Not started', step.skipped.filter(skipped => !skipped.isAffected), createSkipped),
      ...createSection('Affected items', step.items, createItem),
    ];
  }

  function showMap(step) {
    const list = step?.map;

    if (list === undefined) {
      treeList = null;
      tree.replaceChildren(create('p', 'muted', step === null ? 'There is no commit.' : 'The items of this commit are not known.'));
      return;
    }

    // Neighbours mostly have the same items. The tree then stays, and only its marks change.
    if (list !== treeList) {
      treeList = list;
      createTree(data.lists[list]);
    }

    for (const node of treeNodes.values()) {
      node.row.classList.remove('affected');
      node.listItem.classList.remove('has-affected');
      node.marks.replaceChildren();
    }

    for (const item of step.items) {
      addMark(item.path, item.mark, MARKS[item.mark][0]);
    }

    for (const path of step.asked) {
      addMark(path, 'asked', MARKS.asked[0]);
    }

    for (const event of getEvents(step)) {
      addMark(event.item, 'started', `▶ ${event.event}`);
    }

    const first = tree.querySelector('.affected');

    // Only the map scrolls, and not the page.
    if (first !== null) {
      tree.scrollTop += first.getBoundingClientRect().top - tree.getBoundingClientRect().top - tree.clientHeight / 4;
    }
  }

  function addMark(path, mark, text) {
    const node = treeNodes.get(path);

    if (!node) {
      return;
    }

    node.marks.append(createMark(mark, text), ' ');
    node.row.classList.add('affected');

    for (let parent = node; parent; parent = parent.parent) {
      parent.listItem.classList.add('has-affected');
    }
  }

  function createTree(items) {
    treeNodes = new Map();
    const root = create('ul', '');

    // An item comes after the ones that contain it.
    for (const path of items) {
      const parent = findParent(path);
      const name = path === REPOSITORY ? '. (the repository)' : parent && parent.path !== REPOSITORY ? path.slice(parent.path.length + 1) : path;
      const marks = create('span', '');
      const row = create('div', 'node', create('span', '', name), marks);
      const listItem = create('li', '', row);
      treeNodes.set(path, { path, parent, row, marks, listItem, children: null });

      if (!parent) {
        root.append(listItem);
        continue;
      }

      if (!parent.children) {
        parent.children = create('ul', '');
        parent.listItem.append(parent.children);
      }

      parent.children.append(listItem);
    }

    tree.replaceChildren(root);
  }

  function findParent(path) {
    for (let end = path.lastIndexOf('/'); end > 0; end = path.lastIndexOf('/', end - 1)) {
      const parent = treeNodes.get(path.slice(0, end));

      if (parent) {
        return parent;
      }
    }

    return treeNodes.get(REPOSITORY) ?? null;
  }

  function fillFilter(filter, values) {
    filter.replaceChildren(...['', ...values].map(value => {
      const option = create('option', '', value || 'All');
      option.value = value;
      return option;
    }));
  }

  function onKey(event) {
    if (event.defaultPrevented || event.altKey || event.ctrlKey || event.metaKey || event.shiftKey || event.target.closest('input, select')) {
      return;
    }

    const isInList = commitList.contains(event.target);

    if (event.key === 'ArrowRight' || event.key === 'ArrowLeft') {
      stop();
      go(event.key === 'ArrowRight' ? 1 : -1, { withFocus: isInList, keepsPage: true });
    } else if (isInList && ['ArrowUp', 'ArrowDown'].includes(event.key)) {
      stop();
      go(event.key === 'ArrowUp' ? 1 : -1, { withFocus: true });
    } else if (isInList && ['Home', 'End'].includes(event.key)) {
      stop();
      select(visible.at(event.key === 'Home' ? 0 : -1), { withFocus: true });
    } else {
      return;
    }

    event.preventDefault();
  }

  document.title = `Trigger history ${data.range}`;
  byId('notice').textContent = data.notice;
  byId('about').append(...data.about.map(line => create('p', '', line)));
  byId('notes').append(...data.notes.map(note => create('li', 'message', note)));
  byId('legend').append(...Object.entries(MARKS).flatMap(([mark, [name, meaning]]) =>
    [create('dt', '', createMark(mark, name)), create('dd', '', meaning)]));

  fillFilter(filters.item, [...new Set(data.lists.flat())].sort());
  fillFilter(filters.event, [...new Set(steps.flatMap(step => getEvents(step).map(event => event.event)))].sort());
  fillFilter(filters.type, [
    ...[...new Set(steps.flatMap(step => step.types))].sort(),
    ...(steps.some(step => step.types.length < 1) ? [NO_TYPE] : []),
  ]);

  for (const filter of Object.values(filters)) {
    filter.addEventListener('change', () => {
      stop();
      applyFilters();
    });
  }

  byId('previous').addEventListener('click', () => {
    stop();
    go(-1);
  });

  byId('next').addEventListener('click', () => {
    stop();
    go(1);
  });

  byId('play').addEventListener('click', () => (timer === null ? play() : stop()));

  // Who goes into the details wants to read them.
  details.addEventListener('focusin', stop);
  document.addEventListener('keydown', onKey);

  // Also now: a browser can keep the state of the box when it loads the page again.
  const mapFilter = byId('map-affected');
  const filterMap = () => tree.classList.toggle('only-affected', mapFilter.checked);
  mapFilter.addEventListener('change', filterMap);
  filterMap();

  new ResizeObserver(() => document.documentElement.style.setProperty('--toolbar-height', `${toolbar.offsetHeight}px`)).observe(toolbar);
  applyFilters();
})();
