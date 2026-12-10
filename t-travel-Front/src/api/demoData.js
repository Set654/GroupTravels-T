export const covers = [
  { id: 'sea', category: 'sea', name: 'Море', color: '#b0d1ff' },
  { id: 'city', category: 'city', name: 'Город', color: '#fff3b0' },
  { id: 'cabin', category: 'nature', name: 'Природа', color: '#c6f7a9' },
  { id: 'fields', category: 'nature', name: 'Природа', color: '#c6f7a9' },
  { id: 'coast', category: 'sea', name: 'Море', color: '#b0d1ff' },
  { id: 'mountains', category: 'mountain', name: 'Горы', color: '#ffc799' },
];

export const categories = [
  { id: 'food', name: 'Еда', color: '#ffead9' },
  { id: 'leisure', name: 'Развлечения', color: '#fff9d9' },
  { id: 'transport', name: 'Транспорт', color: '#d9e8ff' },
  { id: 'house', name: 'Жильё', color: '#e7ffd9' },
  { id: 'other', name: 'Другое', color: '#dadfe5' },
];

const members = ['Алексей', 'Елена', 'Игорь', 'Марина'];
const expenses = [
  ['Продукты','food',1750], ['Отель','house',8000], ['Автобус','transport',250],
  ['Билеты в театр','leisure',3700], ['Кафе','food',2500],
  ['Продукты','food',1750], ['Билеты','leisure',1750], ['Транспорт','transport',1750],
  ['Ужин','food',1750], ['Экскурсия','leisure',800],
];
const details = [
  { id: 'p1', date: '21 ноября', time: '10:15', title: 'Прибытие на вокзал', description: 'Адрес', document: 'Билет', category: 'transport' },
  { id: 'p2', date: '21 ноября', time: '11:50', title: 'Заселение в отель', description: 'Адрес, номера', document: 'Бронь', category: 'house' },
  { id: 'p3', date: '21 ноября', time: '13:30', title: 'Обед', description: 'Название места, адрес', document: 'Билет', category: 'food' },
  { id: 'p4', date: '22 ноября', time: '11:45', title: 'Поездка в город', description: 'Куда, адрес', document: 'Билет', category: 'transport' },
];

export function makeDemoTrips() {
  return covers.map((cover, index) => ({
    id: String(index + 1), name: 'Название поездки',
    start: '2026-11-21', end: '2026-11-30',
    status: ['active', 'active', 'future', 'future', 'past', 'past'][index],
    cover: cover.id, category: cover.category, photo: '',
    members: [...members], invitations: [],
    expenses: expenses.map(([title, category, amount], i) => ({
      id: `${index + 1}-${i + 1}`, title, category,
      amount, payer: 'Елена', date: '23 ноября, 19:20', receipt: '', demoReceipt: true,
      shares: members.map(name => ({ name, amount: amount / members.length })),
    })),
    debts: index === 0 ? [
      { id:'d1', from:'Алексей', to:'Елена', amount:1500, title:'Ужин в ресторане', split:'equal', paid:false },
      { id:'d2', from:'Игорь', to:'Марина', amount:600, title:'Продукты', split:'manual', paid:false },
      { id:'d3', from:'Елена', to:'Марина', amount:45, title:'Автобус', split:'equal', paid:false },
      { id:'d4', from:'Игорь', to:'Алексей', amount:60, title:'Вода', split:'manual', paid:true },
      { id:'d5', from:'Марина', to:'Елена', amount:3500, title:'Аквапарк', split:'equal', paid:true },
      { id:'d6', from:'Алексей', to:'Игорь', amount:300, title:'Музей', split:'equal', paid:true },
    ] : index === 1 ? [
      { id:'d7', from:'Елена', to:'Алексей', amount:5000, title:'Отель', split:'equal', paid:false },
      { id:'d8', from:'Алексей', to:'Марина', amount:2000, title:'Продукты', split:'equal', paid:false },
    ] : [],
    details: details.map(item => ({ ...item })),
    history: [
      { id:'h1', type:'edit', title:'Алексей изменил расход «Название»', date:'21 ноября, 10:30', change:'500 ₽ → 700 ₽' },
      { id:'h2', type:'add', title:'Алексей добавил расход «Название»', date:'21 ноября, 10:30', change:'700 ₽' },
      { id:'h3', type:'confirm', title:'Алексей подтвердил возврат «Название»', date:'21 ноября, 10:30', change:'700 ₽' },
      { id:'h4', type:'invite', title:'Игорь пригласил Марину', date:'21 ноября, 10:30', change:'Новый участник' },
    ],
  }));
}
