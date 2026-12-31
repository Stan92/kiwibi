import { Room, iconOfRoom, roomIcons } from './rooms';

const room = (icon: string): Room => ({ id: 'r', placeId: 'p', name: 'Salon', icon, things: 0 });

describe('iconOfRoom', () => {
  it("donne l'icône choisie, et une icône neutre pour un code inconnu", () => {
    expect(iconOfRoom(room('kitchen'))).toBe(roomIcons['kitchen'].icon);
    expect(iconOfRoom(room('inconnue'))).toBe(roomIcons['other'].icon);
  });
});
