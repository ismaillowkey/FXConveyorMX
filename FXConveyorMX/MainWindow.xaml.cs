using HelixToolkit.Geometry;
using HelixToolkit.Maths;
using HelixToolkit.SharpDX;
using HelixToolkit.Wpf.SharpDX;
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;

namespace FXConveyorMX
{
    public partial class MainWindow : Window
    {
        public IEffectsManager EffectsManager { get; } = new DefaultEffectsManager();

        // KAMERA
        public HelixToolkit.Wpf.SharpDX.PerspectiveCamera Camera { get; }
            = new HelixToolkit.Wpf.SharpDX.PerspectiveCamera();

        // TRANSFORM
        private readonly Transform3DGroup _workpieceTransform = new Transform3DGroup();
        private readonly TranslateTransform3D _workpieceTranslate = new TranslateTransform3D();

        // MODEL
        private MeshGeometryModel3D _workpieceModel;

        // STATE
        private bool _moveRight;
        private bool _moveLeft;
        private bool _dropping;
        private bool _onConveyor;
        private bool _workpieceActive;

        // POSISI
        private double _workpieceX = -6;
        private double _workpieceY = 1.8;
        private double _workpieceZ = 0;

        private double _workpieceXStartJatuh = -6;

        // KONFIGURASI
        private readonly double _startY = -5.8;
        private readonly double _beltY = 0.75; // Tinggi belt (Frame 0.5 + Belt 0.08 = 0.58, Center box 0.35)
        // Koreksi: Di CreateBox, Y=0.0 adalah center. Belt ada di Y=0.35. Workpiece (tinggi 0.7) center harus di 0.35+0.35=0.7.
        // Tapi code gw sebelumnya pakai _beltY = 0.75. Kita pakai 0.7 aja biar pas.

        private readonly double _beltMinX = -6.2;
        private readonly double _beltMaxX = 6.2;

        // KONFIGURASI RAMP
        private readonly double _rampStartX = 6.8;
        private readonly double _rampAngleDeg = -30.0;
        private readonly double _rampAngleRad = -30.0 * (Math.PI / 180.0);
        private readonly double _rampLength = 6.0;

        private readonly double _dropSpeed = 0.12;
        private readonly double _beltSpeed = 1.8;

        // STATE STOPPER & DIVERT
        private bool _stopperA_On = false;
        private bool _stopperB_On = false;
        private bool _stopperC_On = false;
        private bool _divertingToRamp1 = false;
        private bool _divertingToRamp2 = false;
        private bool _divertingToRamp3 = false;

        // penamping workpiece di turunan
        private int _ramp1Count = 0;
        private int _ramp2Count = 0;
        private int _ramp3Count = 0;
        private const int MAX_CAPACITY = 5;

        // TRANSFORM STOPPER ARM (Biar bisa dianimasikan)
        private readonly RotateTransform3D _stopperARotation = new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 1, 0), 0));
        private readonly RotateTransform3D _stopperBRotation = new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 1, 0), 0));
        private readonly RotateTransform3D _stopperCRotation = new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 1, 0), 0));

        private List<MeshGeometryModel3D> _droppedItems = new List<MeshGeometryModel3D>(); // Tempat parkir barang

        // TIMER
        private readonly DispatcherTimer _timer = new DispatcherTimer();

        public MainWindow()
        {
            InitializeComponent();

            // ATUR KAMERA
            View3D.Camera = this.Camera;

            // Angka 10 itu tinggi kamera (Y), angka 8 itu jarak mundur (Z)
            Camera.Position = new Point3D(0, 10, 8);

            // LookDirection nilainya dilawan (minus) biar tetep nunduk fokus ke tengah
            Camera.LookDirection = new Vector3D(0, -10, -8);

            Camera.UpDirection = new Vector3D(0, 1, 0);
            Camera.FieldOfView = 50;

            DataContext = this;

            BuildScene();
            UpdateWorkpieceTransform();

            _timer.Interval = TimeSpan.FromMilliseconds(16);
            _timer.Tick += Timer_Tick;
            _timer.Start();
        }

        private void BuildScene()
        {
            View3D.Items.Clear();

            // LIGHTS
            View3D.Items.Add(new AmbientLight3D { Color = Colors.White });
            View3D.Items.Add(new DirectionalLight3D { Color = Colors.White, Direction = new Vector3D(-0.5, -1, -0.5) });

            // FLOOR
            View3D.Items.Add(CreateBox(0, -2.0, 0, 30, 0.4, 12, PhongMaterials.LightGray));

            // 1. MAIN CONVEYOR
            View3D.Items.Add(CreateBox(0, 0.0, 0, 14, 0.5, 2.8, PhongMaterials.Gray)); // Frame
            View3D.Items.Add(CreateBox(0, 0.35, 0, 13.6, 0.08, 2.2, PhongMaterials.BlackRubber)); // Belt
            View3D.Items.Add(CreateBox(0, 0.7, -1.2, 14, 0.12, 0.12, PhongMaterials.Silver)); // Rail
            View3D.Items.Add(CreateBox(0, 0.7, 1.2, 14, 0.12, 0.12, PhongMaterials.Silver)); // Rail

            View3D.Items.Add(CreateRoller(-6.8, 0.35, 0));
            View3D.Items.Add(CreateRoller(6.8, 0.35, 0));

            //Legs
            View3D.Items.Add(CreateBox(-5.5, -0.6, -1, 0.18, 1.2, 0.18, PhongMaterials.Gray));
            View3D.Items.Add(CreateBox(-5.5, -0.6, 1, 0.18, 1.2, 0.18, PhongMaterials.Gray));
            View3D.Items.Add(CreateBox(5.5, -0.6, -1, 0.18, 1.2, 0.18, PhongMaterials.Gray));
            View3D.Items.Add(CreateBox(5.5, -0.6, 1, 0.18, 1.2, 0.18, PhongMaterials.Gray));

            // 2. RAMP / TURUNAN CONVEYOR (3 Jalur Nyamping ke Belakang / Sumbu -Z)
            double rampLength = 5.0;
            double rampThickness = 0.12;
            double rampWidth = 1.0; // Lebar turunan disesuaikan biar pas buat silinder (diameter 0.7)
            double beltEdgeZ = -1.1; // Posisi tepi belakang sabuk conveyor
            double beltTopY = 0.39; // Tinggi permukaan sabuk

            // Titik koordinat X untuk ketiga jalur turunan
            double[] rampPositionsX = { -2.0, 2.0, 6.0 };

            for (int i = 0; i < rampPositionsX.Length; i++)
            {
                double xPos = rampPositionsX[i];

                // Bikin base papan turunan (DX=lebar, DY=tebal, DZ=panjang)
                var rampModel = CreateBox(0, 0, 0, rampWidth, rampThickness, rampLength, PhongMaterials.Gray);
                var rampTransform = new Transform3DGroup();

                // 1. Geser pivot ke ujung depan-atas papan
                rampTransform.Children.Add(new TranslateTransform3D(0, -rampThickness / 2, -rampLength / 2));

                // 2. Miringkan ke bawah sejauh 30 derajat (rotasi sumbu X minus agar ujungnya turun ke -Y)
                rampTransform.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(1, 0, 0), -30)));

                // 3. Pasang persis di tepi belakang belt conveyor
                rampTransform.Children.Add(new TranslateTransform3D(xPos, beltTopY, beltEdgeZ));

                rampModel.Transform = rampTransform;
                View3D.Items.Add(rampModel);

                // Bikin Railing Kiri untuk ramp
                var railLeft = CreateBox(0, 0, 0, 0.08, 0.15, rampLength, PhongMaterials.Silver);
                var railLeftTransform = new Transform3DGroup();
                railLeftTransform.Children.Add(new TranslateTransform3D(-rampWidth / 2, 0.075, -rampLength / 2));
                railLeftTransform.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(1, 0, 0), -30)));
                railLeftTransform.Children.Add(new TranslateTransform3D(xPos, beltTopY, beltEdgeZ));
                railLeft.Transform = railLeftTransform;
                View3D.Items.Add(railLeft);

                // Bikin Railing Kanan untuk ramp
                var railRight = CreateBox(0, 0, 0, 0.08, 0.15, rampLength, PhongMaterials.Silver);
                var railRightTransform = new Transform3DGroup();
                railRightTransform.Children.Add(new TranslateTransform3D(rampWidth / 2, 0.075, -rampLength / 2));
                railRightTransform.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(1, 0, 0), -30)));
                railRightTransform.Children.Add(new TranslateTransform3D(xPos, beltTopY, beltEdgeZ));
                railRight.Transform = railRightTransform;
                View3D.Items.Add(railRight);
            }

            // 2.5 VISUAL STOPPER PNEUMATIK (SA02 & SA03)
            // Berada di seberang Ramp 1 dan Ramp 2 (sisi depan conveyor / sumbu +Z)
            var stopperMat = PhongMaterials.LightGray;

            // SA02 - Posisi X sejajar Ramp 1 (-2.0)
            var sa02Box = CreateBox(-2.0, 0.6, 1.4, 0.8, 0.4, 0.6, stopperMat);
            View3D.Items.Add(sa02Box);

            // SA03 - Posisi X sejajar Ramp 2 (2.0)
            var sa03Box = CreateBox(2.0, 0.6, 1.4, 0.8, 0.4, 0.6, stopperMat);
            View3D.Items.Add(sa03Box);

            // 2.6 RAMP / TURUNAN UJUNG KANAN (Arah lurus ke sumbu +X)
            double endRampLength = 6.0;
            double endRampThickness = 0.12;
            double endRampWidth = 2.2; // Lebar disamakan dengan belt utama
            double endRampStartX = 6.8; // Titik ujung kanan conveyor
            double endRampStartY = 0.39; // Tinggi permukaan sabuk

            // Buat base papan turunan
            var endRampModel = CreateBox(0, 0, 0, endRampLength, endRampThickness, endRampWidth, PhongMaterials.Gray);
            var endRampTransform = new Transform3DGroup();

            // 1. Geser pivot ke sudut kiri-atas papan
            endRampTransform.Children.Add(new TranslateTransform3D(endRampLength / 2, -endRampThickness / 2, 0));

            // 2. Rotasi miring ke bawah 30 derajat (sumbu Z)
            endRampTransform.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 0, 1), -30)));

            // 3. Tempel di ujung kanan conveyor
            endRampTransform.Children.Add(new TranslateTransform3D(endRampStartX, endRampStartY, 0));

            endRampModel.Transform = endRampTransform;
            View3D.Items.Add(endRampModel);

            // Railing kiri untuk turunan ujung
            var endRampRailLeft = CreateBox(0, 0, 0, endRampLength, 0.12, 0.12, PhongMaterials.Silver);
            var endRailLeftTransform = new Transform3DGroup();
            endRailLeftTransform.Children.Add(new TranslateTransform3D(endRampLength / 2, 0.06, -1.1));
            endRailLeftTransform.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 0, 1), -30)));
            endRailLeftTransform.Children.Add(new TranslateTransform3D(endRampStartX, endRampStartY, 0));
            endRampRailLeft.Transform = endRailLeftTransform;
            View3D.Items.Add(endRampRailLeft);

            // Railing kanan untuk turunan ujung
            var endRampRailRight = CreateBox(0, 0, 0, endRampLength, 0.12, 0.12, PhongMaterials.Silver);
            var endRailRightTransform = new Transform3DGroup();
            endRailRightTransform.Children.Add(new TranslateTransform3D(endRampLength / 2, 0.06, 1.1));
            endRailRightTransform.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 0, 1), -30)));
            endRailRightTransform.Children.Add(new TranslateTransform3D(endRampStartX, endRampStartY, 0));
            endRampRailRight.Transform = endRailRightTransform;
            View3D.Items.Add(endRampRailRight);

            // 3. WORKPIECE (Silinder / Ban Tiduran)
            _workpieceTransform.Children.Clear();
            _workpieceTransform.Children.Add(_workpieceTranslate);

            double cylRadius = 0.70; // 2x Lipat (Diameter 1.4)
            double cylHeight = 0.40; // 2x Lipat lebih tebal

            // Membuat silinder posisi tiduran dengan center awal di (0,0,0) tanpa line penanda
            _workpieceModel = CreateCylinder(0, 0, 0, cylRadius, cylHeight, PhongMaterials.Red);
            _workpieceModel.Transform = _workpieceTransform;
            View3D.Items.Add(_workpieceModel);

            _workpieceX = _workpieceXStartJatuh; _workpieceY = 1.8; _workpieceZ = 0;
            UpdateWorkpieceTransform();

            double armLength = 3.5;
            #region -- start of stopper A --
            var stopperA = CreateBox(0, 0, 0, armLength, 0.3, 0.15, PhongMaterials.Green);
            var rotA = new Transform3DGroup();
            rotA.Children.Add(new TranslateTransform3D(armLength / 5.5, 0, 0));
            rotA.Children.Add(_stopperARotation);
            rotA.Children.Add(new TranslateTransform3D(-2.0, 0.5, 1.0));
            stopperA.Transform = rotA;
            View3D.Items.Add(stopperA);
            #endregion -- end of stopper A --

            #region -- start of stopper B --
            var stopperB = CreateBox(0, 0, 0, armLength, 0.3, 0.15, PhongMaterials.Green);
            var rotB = new Transform3DGroup();
            rotB.Children.Add(new TranslateTransform3D(armLength / 5.5, 0, 0));
            rotB.Children.Add(_stopperBRotation); // Pastikan ini variabel baru
            rotB.Children.Add(new TranslateTransform3D(2.0, 0.5, 1.0));
            stopperB.Transform = rotB;
            View3D.Items.Add(stopperB);
            #endregion -- end of stopper B --

            #region -- start of stopper C --
            var stopperC = CreateBox(0, 0, 0, armLength, 0.3, 0.15, PhongMaterials.Green);
            var rotC = new Transform3DGroup();
            rotC.Children.Add(new TranslateTransform3D(armLength / 5.5, 0, 0));
            rotC.Children.Add(_stopperCRotation); // Pastikan ini variabel baru
            rotC.Children.Add(new TranslateTransform3D(6.0, 0.5, 1.0));
            stopperC.Transform = rotC;
            View3D.Items.Add(stopperC);
            #endregion -- end of stopper C --

            TxtStatus.Text = "Ready";
        }


        private HelixToolkit.Wpf.SharpDX.MeshGeometryModel3D CreateCylinder(
    double x,
    double y,
    double z,
    double radius,
    double height,
    HelixToolkit.Wpf.SharpDX.PhongMaterial material,
    System.Windows.Media.Media3D.Transform3D transform = null)
        {
            MeshBuilder mb =
                new MeshBuilder(
                    true,
                    true);

            int segments = 64;

            float halfH =
                (float)height / 2f;

            // penting: radius diperkecil biar ukuran balik normal
            float r =
                (float)radius * 0.5f;

            // =========================
            // SIDE WALL
            // =========================

            int i;

            for (i = 0; i < segments; i++)
            {
                double a1 =
                    (System.Math.PI * 2.0 * i) / segments;

                double a2 =
                    (System.Math.PI * 2.0 * (i + 1)) / segments;

                System.Numerics.Vector3 b1 =
                    new System.Numerics.Vector3(
                        (float)(System.Math.Cos(a1) * r),
                        -halfH,
                        (float)(System.Math.Sin(a1) * r));

                System.Numerics.Vector3 b2 =
                    new System.Numerics.Vector3(
                        (float)(System.Math.Cos(a2) * r),
                        -halfH,
                        (float)(System.Math.Sin(a2) * r));

                System.Numerics.Vector3 t1 =
                    new System.Numerics.Vector3(
                        b1.X,
                        halfH,
                        b1.Z);

                System.Numerics.Vector3 t2 =
                    new System.Numerics.Vector3(
                        b2.X,
                        halfH,
                        b2.Z);

                mb.AddQuad(b1, b2, t2, t1);
            }

            // =========================
            // TOP CAP
            // =========================

            System.Numerics.Vector3 topCenter =
                new System.Numerics.Vector3(
                    0f,
                    halfH,
                    0f);

            for (i = 0; i < segments; i++)
            {
                double a1 =
                    (System.Math.PI * 2.0 * i) / segments;

                double a2 =
                    (System.Math.PI * 2.0 * (i + 1)) / segments;

                System.Numerics.Vector3 p1 =
                    new System.Numerics.Vector3(
                        (float)(System.Math.Cos(a1) * r),
                        halfH,
                        (float)(System.Math.Sin(a1) * r));

                System.Numerics.Vector3 p2 =
                    new System.Numerics.Vector3(
                        (float)(System.Math.Cos(a2) * r),
                        halfH,
                        (float)(System.Math.Sin(a2) * r));

                mb.AddTriangle(topCenter, p1, p2);
            }

            // =========================
            // BOTTOM CAP
            // =========================

            System.Numerics.Vector3 bottomCenter =
                new System.Numerics.Vector3(
                    0f,
                    -halfH,
                    0f);

            for (i = 0; i < segments; i++)
            {
                double a1 =
                    (System.Math.PI * 2.0 * i) / segments;

                double a2 =
                    (System.Math.PI * 2.0 * (i + 1)) / segments;

                System.Numerics.Vector3 p1 =
                    new System.Numerics.Vector3(
                        (float)(System.Math.Cos(a1) * r),
                        -halfH,
                        (float)(System.Math.Sin(a1) * r));

                System.Numerics.Vector3 p2 =
                    new System.Numerics.Vector3(
                        (float)(System.Math.Cos(a2) * r),
                        -halfH,
                        (float)(System.Math.Sin(a2) * r));

                mb.AddTriangle(bottomCenter, p2, p1);
            }

            material.AmbientColor =
                material.DiffuseColor;

            material.SpecularColor = Color4.Black;

            HelixToolkit.Wpf.SharpDX.MeshGeometryModel3D model =
                new HelixToolkit.Wpf.SharpDX.MeshGeometryModel3D();

            model.Geometry =
                mb.ToMeshGeometry3D();

            model.Material =
                material;

            model.Transform =
                transform ??
                new System.Windows.Media.Media3D.TranslateTransform3D(
                    x,
                    y,
                    z);

            return model;
        }
        private MeshGeometryModel3D CreateRoller(double x, double y, double z)
        {
            var mb = new MeshBuilder();
            mb.AddCylinder(new Vector3((float)x, (float)y, -1.0f), new Vector3((float)x, (float)y, 1.0f), 0.28f, 36);
            return new MeshGeometryModel3D { Geometry = mb.ToMeshGeometry3D(), Material = PhongMaterials.Silver };
        }

        private MeshGeometryModel3D CreateBox(double x, double y, double z, double dx, double dy, double dz, PhongMaterial material, Transform3D transform = null)
        {
            var mb = new MeshBuilder();
            mb.AddBox(new Vector3((float)x, (float)y, (float)z), (float)dx, (float)dy, (float)dz);
            return new MeshGeometryModel3D { Geometry = mb.ToMeshGeometry3D(), Material = material, Transform = transform ?? Transform3D.Identity };
        }

        private void UpdateWorkpieceTransform()
        {
            // HANYA update koordinat untuk barang yang sedang berjalan
            _workpieceTranslate.OffsetX = _workpieceX;
            _workpieceTranslate.OffsetY = _workpieceY;
            _workpieceTranslate.OffsetZ = _workpieceZ;
        }

        private void SetWorkpieceColor(PhongMaterial material) => _workpieceModel.Material = material;
        private void SetColorButtonsEnabled(bool enabled)
        {
            BtnSilver.IsEnabled = enabled;
            BtnBlack.IsEnabled = enabled;
            BtnRed.IsEnabled = enabled;
        }

        private void StartWorkpiece(PhongMaterial material, string statusText)
        {
            if (_workpieceActive) return; // Kalau lagi jalan, jangan dipencet lagi

            _workpieceActive = true;
            SetColorButtonsEnabled(false); // Kunci tombol saat barang jalan

            // PENTING: Ubah warna model yang baru disiapin di FinishWorkpiece
            SetWorkpieceColor(material);

            StartDrop();
            TxtStatus.Text = statusText;
        }

        private void Red_Click(object sender, RoutedEventArgs e) => StartWorkpiece(PhongMaterials.Red, "Merah dipilih -> workpiece jatuh ke conveyor");
        private void Silver_Click(object sender, RoutedEventArgs e) => StartWorkpiece(PhongMaterials.Silver, "Silver dipilih -> workpiece jatuh ke conveyor");
        private void Black_Click(object sender, RoutedEventArgs e) => StartWorkpiece(PhongMaterials.Black, "Hitam dipilih -> workpiece jatuh ke conveyor");

        private void StartDrop()
        {
            _dropping = true; _onConveyor = false;
            _workpieceX = _workpieceXStartJatuh; _workpieceY = _startY; _workpieceZ = 0;
            UpdateWorkpieceTransform();
        }

        private void FinishWorkpiece()
        {
            _droppedItems.Add(_workpieceModel);

            // 1. Ambil posisi saat ini
            double currentX = _workpieceX;
            double currentZ = _workpieceZ - (_droppedItems.Count * 0.4); // Offset Z biar gak numpuk

            // 2. TURUNIN POSISI Y (Ganti angka 0.2 di bawah ini buat ngatur seberapa turun)
            // Angka 0.2 adalah seberapa banyak lu mau nurunin posisinya dari posisi terakhir dia meluncur
            double currentY = _workpieceY - 0.01;

            // 3. Kunci posisi dengan nilai Y yang udah dikurangin
            _workpieceModel.Transform = new TranslateTransform3D(currentX, currentY, currentZ);

            // 4. Reset Conveyor
            _dropping = false;
            _onConveyor = false;
            _workpieceActive = false;
            SetColorButtonsEnabled(true);
            TxtStatus.Text = "Barang berhenti di turunan";

            // 5. Reset model baru (sama kayak sebelumnya)
            _workpieceX = -6.0; _workpieceY = 1.8; _workpieceZ = 0;
            _workpieceModel = CreateCylinder(0, 0, 0, 0.70, 0.40, PhongMaterials.Silver);

            Transform3DGroup activeGroup = new Transform3DGroup();
            activeGroup.Children.Add(_workpieceTranslate);
            _workpieceModel.Transform = activeGroup;

            View3D.Items.Add(_workpieceModel);
            UpdateWorkpieceTransform();
        }

        private void BtnRight_Down(object sender, RoutedEventArgs e) { _moveRight = true; _moveLeft = false; }
        private void BtnRight_Up(object sender, RoutedEventArgs e) { _moveRight = false; }
        private void BtnLeft_Down(object sender, RoutedEventArgs e) { _moveLeft = true; _moveRight = false; }
        private void BtnLeft_Up(object sender, RoutedEventArgs e) { _moveLeft = false; }

        private void Timer_Tick(object sender, EventArgs e)
        {
            // Animasi Lengan Stopper (CCW - Rotasi Positif)
            var axisA = (AxisAngleRotation3D)_stopperARotation.Rotation;
            axisA.Angle += ((_stopperA_On ? 65.0 : 0.0) - axisA.Angle) * 0.2;

            var axisB = (AxisAngleRotation3D)_stopperBRotation.Rotation;
            axisB.Angle += ((_stopperB_On ? 65.0 : 0.0) - axisB.Angle) * 0.2;

            var axisC = (AxisAngleRotation3D)_stopperCRotation.Rotation;
            axisC.Angle += ((_stopperC_On ? 65.0 : 0.0) - axisC.Angle) * 0.2;

            if (_dropping)
            {
                _workpieceY -= _dropSpeed;
                if (_workpieceY <= 0.69)
                {
                    _workpieceY = 0.69;
                    _dropping = false; _onConveyor = true;
                    TxtStatus.Text = "Workpiece on conveyor";
                }
                UpdateWorkpieceTransform();
                return;
            }

            if (_onConveyor)
            {
                double speed = _beltSpeed * 0.016;

                // Logika Diverting (Belok ke Ramp 1, 2, atau 3)
                // Di dalam Timer_Tick, saat diverter aktif:
                if (_divertingToRamp1 || _divertingToRamp2 || _divertingToRamp3)
                {
                    // 1. Tombol warna aktif saat mulai belok
                    if (_workpieceZ < -0.5 && !_workpieceActive) SetColorButtonsEnabled(true);

                    // 2. Pergerakan Z tetap jalan
                    _workpieceZ -= speed;

                    // 3. Update Y sesuai kemiringan ramp
                    double distZ = -1.1 - _workpieceZ;
                    _workpieceY = 0.69 + (distZ * Math.Tan(_rampAngleRad));

                    // 4. BERHENTI DI TENGAH TURUNAN (Misal di Z = -3.5)
                    // Lu ganti -3.5 dengan angka yang pas sesuai visual ramp lu
                    if (_workpieceZ <= -3.5)
                    {
                        FinishWorkpiece(); // Langsung eksekusi parkir di sini
                        _divertingToRamp1 = _divertingToRamp2 = _divertingToRamp3 = false;
                        return;
                    }

                    UpdateWorkpieceTransform();
                    return;
                }

                // Logika Gerak Lurus & Deteksi Tabrakan
                if (_moveRight)
                {
                    if (_stopperA_On && _workpieceX >= -2.2 && _workpieceX <= -1.8 && _ramp1Count < 5)
                    { _divertingToRamp1 = true; TxtStatus.Text = $"Diverting Ramp 1 ({_ramp1Count}/5)"; }
                    else if (_stopperB_On && _workpieceX >= 1.8 && _workpieceX <= 2.2 && _ramp2Count < 5)
                    { _divertingToRamp2 = true; TxtStatus.Text = $"Diverting Ramp 2 ({_ramp2Count}/5)"; }
                    else if (_stopperC_On && _workpieceX >= 5.8 && _workpieceX <= 6.2 && _ramp3Count < 5)
                    { _divertingToRamp3 = true; TxtStatus.Text = $"Diverting Ramp 3 ({_ramp3Count}/5)"; }
                    else
                    {
                        _workpieceX += speed;
                        _workpieceY = (_workpieceX > _rampStartX) ?
                                      0.69 + ((_workpieceX - _rampStartX) * Math.Tan(_rampAngleRad)) : 0.69;
                    }
                }
                else if (_moveLeft)
                {
                    _workpieceX -= speed;
                    _workpieceY = (_workpieceX > _rampStartX) ?
                                  0.69 + ((_workpieceX - _rampStartX) * Math.Tan(_rampAngleRad)) : 0.69;
                }

                if (_workpieceX > (_rampStartX + _rampLength) || _workpieceX < _beltMinX)
                {
                    FinishWorkpiece();
                    return;
                }
                UpdateWorkpieceTransform();
            }
        }














        private void BtnStopperA_Click(object sender, RoutedEventArgs e)
        {
            _stopperA_On = !_stopperA_On; // Toggle state ON/OFF
        }

        private void BtnStopperB_Click(object sender, RoutedEventArgs e)
        {
            _stopperB_On = !_stopperB_On; // Toggle state ON/OFF
        }

        private void BtnStopperC_Click(object sender, RoutedEventArgs e)
        {
            _stopperC_On = !_stopperC_On; // Toggle state ON/OFF
        }

        private void BtnResetWorkpiece_Click(object sender, RoutedEventArgs e)
        {
            _ramp1Count = 0;
            _ramp2Count = 0;
            _ramp3Count = 0;

            // Jangan lupa reset status stopper kalau mau otomatis aktif lagi
            _stopperA_On = false;
            _stopperB_On = false;
            _stopperC_On = false;

            TxtStatus.Text = "Semua turunan dikosongkan (0/5)";
        }

    }
}