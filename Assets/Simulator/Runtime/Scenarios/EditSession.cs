using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ThermalAirflow
{
    public enum SelectionKind { None, Room, Side, Piece, Thing }

    /// <summary>What is selected, by position in the lists, so it survives each edit's fresh copy.</summary>
    public struct Selection
    {
        public SelectionKind Kind;
        public int Room, Side, Piece, Thing;

        public bool InRoom => Kind is SelectionKind.Room or SelectionKind.Side or SelectionKind.Piece;
        public static Selection OfRoom(int room) => new() { Kind = SelectionKind.Room, Room = room };
        public static Selection OfSide(int room, int side) => new() { Kind = SelectionKind.Side, Room = room, Side = side };
        public static Selection OfPiece(int room, int side, int piece) => new() { Kind = SelectionKind.Piece, Room = room, Side = side, Piece = piece };
        public static Selection OfThing(int thing) => new() { Kind = SelectionKind.Thing, Thing = thing };
    }

    /// <summary>The apartment being edited, with undo. A change that doesn't fit is refused and explained.</summary>
    public sealed class EditSession
    {
        const int MostSteps = 60;

        readonly List<Apartment> undo = new(), redo = new();
        Selection selected;

        public Apartment Apartment { get; private set; }
        /// <summary>Why the last change was refused, or null.</summary>
        public string Problem { get; private set; }
        public bool CanUndo => undo.Count > 0;
        public bool CanRedo => redo.Count > 0;
        public event Action Changed, SelectionChanged;

        public EditSession(Apartment apartment) => Apartment = apartment;

        public Selection Selected
        {
            get => selected;
            set
            {
                selected = value;
                Problem = null;
                KeepSelectionValid();
                SelectionChanged?.Invoke();
            }
        }

        public object SelectedThing => selected.Kind == SelectionKind.Thing ? ApartmentEdit.Things(Apartment).ElementAt(selected.Thing) : null;

        public bool Do(Action<Apartment> change)
        {
            Apartment next;
            try
            {
                next = ApartmentEdit.Apply(Apartment, change);
            }
            catch (LayoutException e)
            {
                Problem = e.Message;
                SelectionChanged?.Invoke();
                return false;
            }
            undo.Add(Apartment);
            if (undo.Count > MostSteps) undo.RemoveAt(0);
            redo.Clear();
            Use(next);
            return true;
        }

        /// <summary>Changes the selected thing in the copy.</summary>
        public bool DoThing(Action<Apartment, object> change)
        {
            int index = selected.Thing;
            return Do(a => change(a, ApartmentEdit.Things(a).ElementAt(index)));
        }

        /// <summary>Opens another apartment. It can be undone too.</summary>
        public void Replace(Apartment apartment)
        {
            undo.Add(Apartment);
            redo.Clear();
            selected = default;
            Use(apartment);
        }

        public void Undo() => Step(undo, redo);
        public void Redo() => Step(redo, undo);

        void Step(List<Apartment> from, List<Apartment> to)
        {
            if (from.Count == 0) return;
            to.Add(Apartment);
            Apartment next = from[^1];
            from.RemoveAt(from.Count - 1);
            Use(next);
        }

        void Use(Apartment apartment)
        {
            Apartment = apartment;
            Problem = null;
            KeepSelectionValid();
            Changed?.Invoke();
        }

        void KeepSelectionValid()
        {
            Selection s = selected;
            bool valid = s.Kind switch
            {
                SelectionKind.Thing => s.Thing < ApartmentEdit.Things(Apartment).Count(),
                SelectionKind.None => true,
                _ => s.Room < Apartment.rooms.Count
            };
            if (!valid) selected = default;
            else if (s.Kind is SelectionKind.Side or SelectionKind.Piece)
            {
                Room room = Apartment.rooms[s.Room];
                if (s.Side >= room.sides.Count) selected = Selection.OfRoom(s.Room);
                else if (s.Kind == SelectionKind.Piece && s.Piece >= room.sides[s.Side].pieces.Count) selected = Selection.OfSide(s.Room, s.Side);
            }
        }
    }
}
