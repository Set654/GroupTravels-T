const photos = {
  'cover-sea': '7d8dab331e592ed654fd417a46189e122e844996',
  'cover-city': '639ddaa13a579c5d132db59663eba2337ab6384f',
  'cover-cabin': '91463a7822f98114edfaa0707e126e963dcbdfcd',
  'cover-fields': '86bd7638db8a75333fd1f179879ad6f02add751a',
  'cover-coast': '8a45ab6577c7621e062168237f8717f9c3ee9161',
  'cover-mountains': '4dc84b2d6347e7243c4523470de4030f7c98a244',
  'avatar-1': '56e3f87ee3de9c99bb4748f68d2c1abde17c5c6a',
  'avatar-2': '68be086bbf69b2c20f7e0ddafd3e624a02ce617f',
    'avatar-4': 'fd1d1365923e4cee6c66d8a0c41786b74d0666b1'
};
const icons = {
  sun: '406:1596', calendar: '406:1591', users: '366:2391', receipt: '406:1585', clear: '430:1783', arrow: '252:3245', food: '401:3610', sea: '381:1564', nature: '381:1565', city: '381:1566', mountain: '381:1567', house: '401:3609', leisure: '406:1588', transport: '406:1598', other: '402:3617'
};
figma.showUI(__html__, {width: 400, height: 260});
figma.ui.onmessage = async message => {
  if (message.type !== 'export') return;
  const files = [];
  const errors = [];
  for (const [name, hash] of Object.entries(photos)) {
    try {
      const image = figma.getImageByHash(hash);
      if (!image) throw new Error('Изображение не найдено');
      files.push({name: name + '.png', photo: true, bytes: await image.getBytesAsync()});
    } catch (e) { errors.push(name + ': ' + e.message); }
  }
  for (const [name, id] of Object.entries(icons)) {
    try {
      const node = await figma.getNodeByIdAsync(id);
      if (!node) throw new Error('Слой не найден');
      files.push({name: name + '.svg', bytes: await node.exportAsync({format: 'SVG'})});
    } catch (e) { errors.push(name + ': ' + e.message); }
  }
  figma.ui.postMessage({type: 'files', files, errors});
};
