# Apartment airflow and temperature

Build your home in 3D, one floor at a time, and see how air and heat move through it. Try different places for the air
conditioner before anyone drills a hole.

**[Open the simulator](https://anetasargsyan.github.io/thermal-airflow/)** in a current version of Chrome or Edge on a
Windows or Mac computer. Everything runs on your computer, and nothing you build is uploaded.

![The sample apartment with warm air spreading from the air conditioner](guide/apartment.png)

## Look around

You arrive in a sample apartment with the heating on.

- **Drag** to turn the view, **drag with the right button** to move it, and **scroll** to zoom.
- The moving particles are the air. Orange ones are warmer than the average, blue ones are colder.
- **Slice** shows the temperature or air speed at one height. Point at it to read a value. **All voxels** shows the whole room
  at once, and **Hide** leaves only the moving air.
- On the right, switch devices on and off and set the outdoor temperature. The graph shows how each room changes.

## Build your home

1. Choose **Start new**. You see one empty room from above, on the **Plan**. What you had open is saved first.
2. Drag the walls until the room has the right size, or click a wall and type its length. Drag on the empty ground to draw
   the next room. Rooms that touch share a wall. Drag the middle of a room to move it.
3. Switch between **Plan** and **3D view** whenever you like. Click a floor to set the ceiling height.
4. Click a wall where you want a window, door, radiator or air conditioner, and choose it under **Add here**. It goes to the
   nearest spot where it fits. Drag it along the wall, or type its size, its height from the floor and its distance from the
   corner.
5. To take a wall away, click it and choose **Remove this wall**. For part of it, click the wall again and choose **Remove this
   stretch**. Air then passes freely, between rooms or to the outdoors. **Put the wall back** brings it back. **Make it all
   windows** fills the wall with glass from floor to ceiling.
6. For a heated floor, click the room, then choose **Add** and **Heated floor**. Drag the middle of the red coils to move
   them and the edges to change their size, or type the numbers. It starts warm. To see
   how long it takes to warm up, usually an hour or two, switch off **Already warm at the start** and choose **20×** in **Simulate**.
7. Set the wall type and what is behind each wall: outdoors, a neighbour or an unheated space. This decides how much heat
   you lose.

If a change doesn't fit, the panel says why and nothing happens. **Undo** takes back any change. For a house with several
storeys, build each one separately.

## Find a place for the air conditioner

1. In **Edit**, click a wall, choose **Air conditioner** under **Add here**, and type its heating and cooling power from the
   maker's data sheet.
   Without this step, a common unit is used.
2. In **Compare**, **AC position** is already chosen. Click the walls where the unit could hang, or choose
   **Suggest places on outer walls**.
3. Choose **Run**. Each place starts the same way and runs for the same time, which can take a while. The result says
   which place gets your rooms closest to the wanted temperature, and shows every room's temperature and air speed.
4. Choose **Use this place** to move the unit there. Then watch in **Simulate** where the air goes, and look for strong air
   where you sit or sleep.

**Compare** can also try other outdoor temperatures, AC sizes, open or closed doors, a second unit, or versions of your home
that you saved.

## Keep your work

Your home comes back when you return in the same browser. **Save** keeps several versions there. Clearing the browser's data
deletes them, so use **Export everything** to get one file with all of them. **Import file** brings it back, on any computer.

## How far to trust it

Differences between two versions are more reliable than the temperatures themselves. Nothing has been compared with a real
home yet, and sunlight and humidity are left out. Use it to compare ideas, not to choose the size of a unit. For results that
matter, use **Normal 10 cm** or **Fine 5 cm** voxels. [How accurate it is](https://github.com/anetasargsyan/thermal-airflow/blob/main/VALIDATION.md)
has the measurements.

## If it doesn't start

The simulator needs WebGPU, so use Chrome or Edge with graphics acceleration turned on. If it runs slowly, choose **Fast 20 cm**.

To build or change the simulator itself, read the
[development notes](https://github.com/anetasargsyan/thermal-airflow/blob/main/DEVELOPMENT.md).
